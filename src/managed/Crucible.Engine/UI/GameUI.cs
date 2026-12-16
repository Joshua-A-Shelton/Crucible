using Crucible.Assets;
using Crucible.Loop;
using Crucible.Platform;
using Crucible.Render;

namespace Crucible.UI;

/// <summary>
/// The game's UI (ADR 0167): one root the engine owns, so a game only sets
/// its content. The engine gives it the game's window and display scale,
/// draws it after Tonemap once it has content, feeds it input, themes it
/// with the project's UI theme over the default, and clears it when the
/// game stops (each Play in the editor starts empty). Main thread only.
/// </summary>
public static class GameUI
{
    private const string StepName = "UI";

    private static bool _active;
    private static bool _inserted;
    private static bool _blocked;
    private static AssetId _themeLoaded;
    private static bool _themeStale;
    private static bool _warnedFont;

    /// <summary>The game's root: set its <see cref="UIRoot.Content"/> to show UI.</summary>
    public static UIRoot Root { get; } = new();

    /// <summary>Whether the game is running, so its UI is shown (between the host's or Play's start and stop).</summary>
    internal static bool IsActive => _active;

    /// <summary>
    /// The game starts: its window (default when headless), and the one
    /// surface its UI draws on (null for every surface the schedule draws).
    /// </summary>
    internal static void Begin(WindowHandle window, SurfaceHandle? surface)
    {
        _active = true;
        _blocked = false;
        Root.Window = window;
        Root.DrawsOn = surface;
        Root.PointerOrigin = default;
        Root.TakesInput = true;
        _themeLoaded = AssetId.None;
        _themeStale = true;
        _warnedFont = false;
        Root.TextLacksFont = false;
        Update();
    }

    /// <summary>The game stops: its UI is cleared and leaves the schedule and its window.</summary>
    internal static void End()
    {
        if (!_active)
        {
            return;
        }
        _active = false;
        for (int i = Root.Popups.Count - 1; i >= 0; --i)
        {
            Root.ClosePopup(Root.Popups[i]);
        }
        Root.Content = null;
        Root.Window = default;
        if (_inserted)
        {
            if (RenderSchedule.Default.StepNames.Contains(StepName))
            {
                RenderSchedule.Default.Remove(StepName);
            }
            _inserted = false;
        }
    }

    /// <summary>An asset was imported again (the editor): the theme reloads if it's the one.</summary>
    internal static void AssetChanged(AssetId id)
    {
        if (id == _themeLoaded || id == RuntimeSettings.Current.UITheme)
        {
            _themeStale = true;
        }
    }

    /// <summary>
    /// Each frame, before the UI's input: the theme when it changed or is
    /// first readable, and the render step once there's something to draw.
    /// </summary>
    internal static void Update()
    {
        if (!_active)
        {
            return;
        }
        AssetId wanted = RuntimeSettings.Current.UITheme;
        if (wanted != _themeLoaded || _themeStale)
        {
            LoadTheme(wanted);
        }
        if (!_inserted && !_blocked && Root.Content is not null)
        {
            Insert();
        }
        if (Root.TextLacksFont && !_warnedFont)
        {
            // The engine has no font of its own (ADR 0168): new projects get one in their theme.
            Diagnostics.Log.Warning("Crucible.UI: the game's UI has text but no font to draw it with: set Font in the " +
                                    "UI theme (a \"*\" rule gives every element one) or GameUI.Root.DefaultFont");
            _warnedFont = true;
        }
    }

    private static void LoadTheme(AssetId wanted)
    {
        if (ReadTheme(wanted) is not { } theme)
        {
            return; // not yet: the asset source isn't installed, or the asset isn't imported
        }
        Root.Theme = theme;
        _themeLoaded = wanted;
        _themeStale = false;
    }

    /// <summary>
    /// The game's theme from a style asset over the default one (the layout
    /// editor's preview too); the default alone for none, or if it can't be
    /// read (logged). Null while the asset isn't there yet.
    /// </summary>
    /// <summary>
    /// A theme over the default one, as the game gets it: the default's own
    /// with the theme's tokens, then its styles (the UI Theme Editor's
    /// preview, ADR 0173).
    /// </summary>
    internal static Theme OverDefault(Theme read)
    {
        Theme theme = Theme.CreateDefault();
        AddOver(theme, read);
        return theme;
    }

    // Its tokens first, then its styles, which may name them (as the editor's theme does).
    private static void AddOver(Theme theme, Theme read)
    {
        foreach ((string name, object value) in read.Tokens)
        {
            theme.SetToken(name, value);
        }
        foreach (Style rule in read.Styles)
        {
            theme.Add(rule);
        }
    }

    internal static Theme? ReadTheme(AssetId wanted)
    {
        Theme theme = Theme.CreateDefault();
        if (wanted.IsNone)
        {
            return theme;
        }
        if (AssetSource.Read(wanted) is not { } bytes)
        {
            return null;
        }
        try
        {
            AddOver(theme, Theme.Load(bytes));
        }
        catch (InvalidDataException exception)
        {
            Diagnostics.Log.Error($"Crucible.UI: the UI theme {wanted} can't be read ({exception.Message}): the default theme is used");
        }
        return theme;
    }

    private static void Insert()
    {
        RenderSchedule schedule = RenderSchedule.Default;
        IReadOnlyList<string> names = schedule.StepNames;
        if (names.Contains(StepName))
        {
            // A game that adds a "UI" step of its own (as before ADR 0167) keeps it.
            Diagnostics.Log.Warning("Crucible.UI: the render schedule already has a \"UI\" step, so GameUI.Root isn't drawn");
            _blocked = true;
            return;
        }
        if (names.Contains("Tonemap"))
        {
            schedule.InsertAfter("Tonemap", StepName, Root);
        }
        else
        {
            schedule.Add(StepName, Root);
        }
        _inserted = true;
    }
}

/// <summary>Keeps <see cref="GameUI"/>'s theme and render step current, before the UI's input.</summary>
internal sealed class GameUISystem : GameSystem
{
    public override void Run(FrameContext context) => GameUI.Update();
}
