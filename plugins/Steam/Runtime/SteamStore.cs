using System.Drawing;
using Crucible.Hosting;
using Crucible.Input;
using Crucible.Loop;
using Crucible.Render;
using Crucible.Store;

namespace Crucible.Steam;

/// <summary>
/// Steam as the game's store (ADR 0145): a packaged game with a Steam app ID
/// (Build Settings) starts Steam as its first frame begins. A game started
/// outside Steam is started again through it (Steam's
/// <c>RestartAppIfNecessary</c>), unless its package has a
/// <c>steam_appid.txt</c>, as Development packages do. Without Steam running,
/// or its library, the game runs on without a store, saying why. The
/// editor's Play never starts it. Each frame, Steam's callbacks are taken
/// (the overlay's opening and closing) and Steam Input read.
/// </summary>
[System(Phases.BeginFrame)]
public sealed unsafe class SteamSystem : GameSystem
{
    private int _pipe;
    private SteamStore? _store;
    private SteamInputSource? _input;

    public override void Start(FrameContext context)
    {
        uint app = Assets.RuntimeSettings.Current.SteamAppId;
        if (app == 0 || ProjectStartup.OpenedArchive is null)
        {
            Enabled = false;
            return;
        }
        if (SteamApi.Load() is { } problem)
        {
            Diagnostics.Log.Warning($"Crucible.Steam: running without Steam: {problem}");
            Enabled = false;
            return;
        }
        if (SteamApi.RestartAppIfNecessary(app) != 0)
        {
            Diagnostics.Log.Info("Crucible.Steam: started outside Steam, so started again through it");
            context.QuitRequested = true;
            Enabled = false;
            return;
        }
        byte* error = stackalloc byte[1024];
        error[0] = 0;
        int result = SteamApi.InitFlat(error);
        if (result != 0)
        {
            string why = SteamApi.FromText(error);
            Diagnostics.Log.Warning($"Crucible.Steam: running without Steam: it didn't start ({(why.Length > 0 ? why : $"result {result}")})");
            Enabled = false;
            return;
        }
        SteamApi.ManualDispatchInit();
        _pipe = SteamApi.GetHSteamPipe();
        _input = SteamInputSource.Start();
        _store = new SteamStore(_input);
        Store.Store.Install(_store);
        Diagnostics.Log.Info($"Crucible.Steam: running under Steam (app {app}){(_input is null ? "" : ", Steam Input on")}");
    }

    public override void Run(FrameContext context)
    {
        SteamApi.ManualDispatchRunFrame(_pipe);
        SteamApi.CallbackMsg message;
        while (SteamApi.ManualDispatchGetNextCallback(_pipe, &message) != 0)
        {
            if (message.Callback == SteamApi.CallbackOverlayActivated && message.ParamSize >= 1)
            {
                _store?.Overlay(message.Param[0] != 0);
            }
            SteamApi.ManualDispatchFreeLastCallback(_pipe);
        }
        _input?.Update();
    }

    public override void Stop(FrameContext context)
    {
        if (_store is null)
        {
            return;
        }
        _input?.Stop();
        Store.Store.Install(null);
        _store = null;
        SteamApi.Shutdown();
    }
}

/// <summary>Steam's achievements, stats, rich presence, overlay, keyboard, and glyphs (ADR 0145).</summary>
internal sealed unsafe class SteamStore(SteamInputSource? input) : StoreBackend
{
    private readonly nint _stats = SteamApi.UserStats();
    private readonly nint _friends = SteamApi.Friends();
    private readonly nint _utils = SteamApi.Utils();

    public override string Name => "Steam";

    public void Overlay(bool open) => ReportOverlay(open);

    public override bool UnlockAchievement(string id)
    {
        fixed (byte* name = SteamApi.Text(id))
        {
            // Stored at once, so Steam shows its notification now.
            return SteamApi.SetAchievement(_stats, name) != 0 && SteamApi.StoreStats(_stats) != 0;
        }
    }

    public override bool IsAchievementUnlocked(string id)
    {
        byte achieved = 0;
        fixed (byte* name = SteamApi.Text(id))
        {
            return SteamApi.GetAchievement(_stats, name, &achieved) != 0 && achieved != 0;
        }
    }

    public override void ShowAchievementProgress(string id, uint current, uint max)
    {
        fixed (byte* name = SteamApi.Text(id))
        {
            SteamApi.IndicateAchievementProgress(_stats, name, current, max);
        }
    }

    public override bool ClearAchievement(string id)
    {
        fixed (byte* name = SteamApi.Text(id))
        {
            return SteamApi.ClearAchievement(_stats, name) != 0 && SteamApi.StoreStats(_stats) != 0;
        }
    }

    public override int GetIntStat(string name)
    {
        int value = 0;
        fixed (byte* text = SteamApi.Text(name))
        {
            SteamApi.GetStatInt32(_stats, text, &value);
        }
        return value;
    }

    public override bool SetIntStat(string name, int value)
    {
        fixed (byte* text = SteamApi.Text(name))
        {
            return SteamApi.SetStatInt32(_stats, text, value) != 0;
        }
    }

    public override float GetFloatStat(string name)
    {
        float value = 0;
        fixed (byte* text = SteamApi.Text(name))
        {
            SteamApi.GetStatFloat(_stats, text, &value);
        }
        return value;
    }

    public override bool SetFloatStat(string name, float value)
    {
        fixed (byte* text = SteamApi.Text(name))
        {
            return SteamApi.SetStatFloat(_stats, text, value) != 0;
        }
    }

    public override bool SaveStats() => SteamApi.StoreStats(_stats) != 0;

    public override bool SetPresence(string key, string value)
    {
        fixed (byte* k = SteamApi.Text(key))
        fixed (byte* v = SteamApi.Text(value))
        {
            return SteamApi.SetRichPresence(_friends, k, v) != 0;
        }
    }

    public override void ClearPresence() => SteamApi.ClearRichPresence(_friends);

    // On the Steam Deck (or other Steam hardware), or in Big Picture.
    public override bool HasKeyboard => SteamApi.IsRunningOnSteamHardware(_utils) != 0 || SteamApi.IsSteamInBigPictureMode(_utils) != 0;

    // k_EFloatingGamepadTextInputModeModeSingleLine (0) or MultipleLines (1).
    public override bool ShowKeyboard(Rectangle field, bool multiline) =>
        SteamApi.ShowFloatingGamepadTextInput(_utils, multiline ? 1 : 0, field.X, field.Y, field.Width, field.Height) != 0;

    public override TextureHandle GlyphFor(InputAction action) => input?.Glyph(action) ?? default;
}
