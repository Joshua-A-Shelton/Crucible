using System.Numerics;
using Crucible.Input;
using Crucible.Render;
using InputApi = Crucible.Input.Api;

namespace Crucible.Steam;

/// <summary>
/// Steam Input as a source of the game's actions (ADR 0145). Steam knows the
/// actions by the in-game actions file Build writes from the input asset
/// (<c>game_actions_&lt;AppId&gt;.vdf</c>): each action and set by its name.
/// Each frame the controllers Steam handles drive the actions, as one more
/// binding (<c>setExternalAction</c>): a digital action held if any holds
/// it, an analog one the strongest. Steam keeps one action set active: the
/// game's first enabled set is it, and its other enabled sets are layers.
/// Prompts' glyphs come from Steam, for the last controller used.
/// </summary>
internal sealed unsafe class SteamInputSource
{
    private const ulong AllControllers = ulong.MaxValue; // STEAM_INPUT_HANDLE_ALL_CONTROLLERS

    private readonly nint _input;
    private ulong[] _actions = []; // by action, from 1; 0 until Steam knows it
    private ulong[] _sets = [];
    private readonly ulong[] _controllers = new ulong[SteamApi.MaxControllers];
    private ulong _lastController;
    private string _activeSets = "";
    private bool _driving;
    private readonly Dictionary<string, TextureHandle> _glyphs = new(StringComparer.Ordinal);

    private SteamInputSource(nint input) => _input = input;

    /// <summary>Steam Input started, or null if it doesn't.</summary>
    public static SteamInputSource? Start()
    {
        nint input = SteamApi.Input();
        // Explicitly run each frame, before reading.
        return input != 0 && SteamApi.InputInit(input, 1) != 0 ? new SteamInputSource(input) : null;
    }

    public void Stop()
    {
        Release();
        foreach (TextureHandle glyph in _glyphs.Values)
        {
            Crucible.Render.Api.UnloadTexture(glyph);
        }
        _glyphs.Clear();
        SteamApi.InputShutdown(_input);
    }

    public void Update()
    {
        SteamApi.InputRunFrame(_input, 0);
        uint count = InputApi.ActionCount();
        if (_actions.Length != count + 1 || _sets.Length != InputApi.ActionSetCount() + 1)
        {
            // The game's actions (re)loaded: looked up again.
            Release();
            _actions = new ulong[count + 1];
            _sets = new ulong[InputApi.ActionSetCount() + 1];
            _activeSets = "";
        }
        Resolve();
        int controllers;
        fixed (ulong* handles = _controllers)
        {
            controllers = SteamApi.GetConnectedControllers(_input, handles);
        }
        if (controllers <= 0)
        {
            Release();
            return;
        }
        ActivateSets();
        _driving = true;
        for (uint i = 1; i <= count; ++i)
        {
            InputAction action = new() { Value = i };
            ulong handle = _actions[i];
            if (handle == 0)
            {
                continue;
            }
            Vector2 value = default;
            for (int c = 0; c < controllers; ++c)
            {
                Vector2 read = InputApi.ActionKind(action) == ActionKind.Digital
                    ? SteamApi.GetDigitalActionData(_input, _controllers[c], handle) is { State: not 0 } ? new Vector2(1, 0) : default
                    : Analog(_controllers[c], handle);
                if (read.LengthSquared() > value.LengthSquared())
                {
                    value = read;
                    _lastController = _controllers[c];
                }
            }
            InputApi.SetExternalAction(action, value);
        }
    }

    private Vector2 Analog(ulong controller, ulong handle)
    {
        SteamApi.AnalogActionData data = SteamApi.GetAnalogActionData(_input, controller, handle);
        return data.Active != 0 ? new Vector2(data.X, data.Y) : default;
    }

    // Handles Steam doesn't know yet (its configuration loads after Init) are asked for again.
    private void Resolve()
    {
        for (uint i = 1; i < _actions.Length; ++i)
        {
            if (_actions[i] == 0)
            {
                InputAction action = new() { Value = i };
                fixed (byte* name = SteamApi.Text(InputApi.ActionName(action)))
                {
                    _actions[i] = InputApi.ActionKind(action) == ActionKind.Digital
                        ? SteamApi.GetDigitalActionHandle(_input, name)
                        : SteamApi.GetAnalogActionHandle(_input, name);
                }
            }
        }
        for (uint i = 1; i < _sets.Length; ++i)
        {
            if (_sets[i] == 0)
            {
                fixed (byte* name = SteamApi.Text(InputApi.ActionSetName(new InputActionSet { Value = i })))
                {
                    _sets[i] = SteamApi.GetActionSetHandle(_input, name);
                }
            }
        }
    }

    // The game's first enabled set active, its other enabled sets layers; again whenever they change.
    private void ActivateSets()
    {
        List<ulong> enabled = [];
        for (uint i = 1; i < _sets.Length; ++i)
        {
            if (_sets[i] != 0 && InputApi.IsActionSetEnabled(new InputActionSet { Value = i }))
            {
                enabled.Add(_sets[i]);
            }
        }
        string key = string.Join(",", enabled);
        if (key == _activeSets || enabled.Count == 0)
        {
            return;
        }
        _activeSets = key;
        SteamApi.ActivateActionSet(_input, AllControllers, enabled[0]);
        SteamApi.DeactivateAllActionSetLayers(_input, AllControllers);
        foreach (ulong layer in enabled.Skip(1))
        {
            SteamApi.ActivateActionSetLayer(_input, AllControllers, layer);
        }
    }

    // No controller: Steam's values taken away.
    private void Release()
    {
        if (!_driving)
        {
            return;
        }
        _driving = false;
        for (uint i = 1; i <= InputApi.ActionCount(); ++i)
        {
            InputApi.SetExternalAction(new InputAction { Value = i }, default);
        }
    }

    /// <summary>An action's glyph for the last controller used, Steam's picture for its first input; none without one.</summary>
    public TextureHandle Glyph(InputAction action)
    {
        if (_lastController == 0 || action.Value == 0 || action.Value >= _actions.Length || _actions[action.Value] == 0 ||
            _activeSets.Length == 0)
        {
            return default;
        }
        ulong set = ulong.Parse(_activeSets.Split(',')[0], System.Globalization.CultureInfo.InvariantCulture);
        int* origins = stackalloc int[SteamApi.MaxOrigins];
        int found = InputApi.ActionKind(action) == ActionKind.Digital
            ? SteamApi.GetDigitalActionOrigins(_input, _lastController, set, _actions[action.Value], origins)
            : SteamApi.GetAnalogActionOrigins(_input, _lastController, set, _actions[action.Value], origins);
        if (found <= 0)
        {
            return default;
        }
        // k_ESteamInputGlyphSize_Medium (128 px), the knocked-out style.
        string path = SteamApi.FromText(SteamApi.GetGlyphPNGForActionOrigin(_input, origins[0], 1, 0));
        if (path.Length == 0)
        {
            return default;
        }
        if (!_glyphs.TryGetValue(path, out TextureHandle glyph))
        {
            glyph = PngTexture.Load(path);
            _glyphs[path] = glyph;
        }
        return glyph;
    }
}
