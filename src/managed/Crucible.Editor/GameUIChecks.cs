using System.Numerics;
using Crucible.Assets;
using Crucible.Loop;
using Crucible.Platform;
using Crucible.Render;
using Crucible.UI;
using V = Crucible.Editor.ViewportChecks;

namespace Crucible.Editor;

/// <summary>
/// The game's UI root checking itself headless in the editor's Play (ADR
/// 0167), for CTest's launcher.jit.game-ui: run with the Diorama's project,
/// <c>--game-arg check-game-ui=&lt;file.png&gt;</c>, and a settings file of its
/// own. Before Play the root isn't running; Play starts it on the main
/// window, drawing only on the Game panel's image, laid out to the panel's
/// size; the project's UI theme styles it, and reloads when its file
/// changes; a click in the panel reaches its button only while the panel
/// has the input; Stop clears it and takes its step out of the schedule.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class GameUIChecks : GameSystem
{
    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _capture = "";

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-game-ui", out string? capture))
        {
            Enabled = false;
            return;
        }
        _capture = capture;
        _script = Script().GetEnumerator();
        _wait = 3;
    }

    public override void Run(FrameContext context)
    {
        if (_script is null || _wait-- > 0)
        {
            return;
        }
        try
        {
            if (_script.MoveNext())
            {
                _wait = _script.Current;
                return;
            }
        }
        catch (Exception exception)
        {
            Check(false, "the script ran", exception.ToString());
        }
        _script = null;
        Shell.Current?.Stop();
        Console.WriteLine(_failures == 0
            ? $"GameUIChecks: all {_checks} checks passed"
            : $"GameUIChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private const string Red = "#ff2020", Blue = "#2040ff";

    private static string Style(string color) =>
        $$"""{ "$guid": "6b1f0c3e-2d4a-4f8e-9a17-0c5e3d2b7a41", "Tokens": { "game-button": "{{color}}" }, "Styles": [ { "Selector": "Button.game", "Set": { "Background": "@game-button" } } ] }""";

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        AssetChecks.OpenCopy(shell, Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_capture))!, "game-ui-project"),
            Path.Combine("Assets", "Scenes", "Village.crscene"));
        shell.RestoreLayout(null);
        yield return 3;

        // The project's UI theme: a style made a token red on the game's buttons.
        Project project = shell.Project!;
        string stylePath = Path.Combine(project.AssetsFolder, "GameTheme.crstyle");
        File.WriteAllText(stylePath, Style(Red));
        shell.RefreshAssets();
        AssetEntry? style = shell.Database!.Assets.FirstOrDefault(asset => asset.Path == "GameTheme.crstyle");
        Check(style is not null, "the style is imported",
            string.Join(",", shell.Database!.Assets.Select(asset => asset.Path)));
        if (style is null)
        {
            yield break;
        }
        project.SetUITheme(style.Id);
        RuntimeSettings.Install(project.RuntimeSettings);
        Check(Project.Open(project.ProjectFilePath).UITheme == style.Id, "the project file keeps the UI theme");
        Check(!GameUI.IsActive, "the game's UI isn't running before Play");

        // Play: the root starts, on the main window.
        shell.Play();
        yield return 3;
        Check(GameUI.IsActive, "Play starts the game's UI");
        GameView? view = shell.Main.DockSpace.Panels.OfType<GamePanel>().FirstOrDefault()?.View;
        Check(view is not null, "the Game panel is shown");
        if (view is null)
        {
            yield break;
        }
        UIRoot game = GameUI.Root;
        Check(game.Window.Value == shell.Main.Window.Value, "the root takes the main window's input");
        Check(game.DrawsOn is { } on && on.Value == view.Surface.Value, "it draws only on the Game panel's image");
        Check(game.Theme is { } theme && theme.TryGetToken("game-button", out _), "the project's UI theme styles it");

        // Content: a red button in the middle, drawn after Tonemap.
        Button button = new("Press") { Width = 160, Height = 60 };
        button.Classes.Add("game");
        int clicks = 0;
        button.Clicked += _ => ++clicks;
        AnchorPanel page = new();
        AnchorPanel.SetAnchors(button, Anchors.Center);
        page.Add(button);
        Check(!RenderSchedule.Default.StepNames.Contains("UI"), "no UI step before there's content");
        game.Content = page;
        yield return 4;
        List<string> steps = [.. RenderSchedule.Default.StepNames];
        Check(steps.Contains("UI") && steps.IndexOf("UI") == steps.IndexOf("Tonemap") + 1, "content puts its step after Tonemap",
            string.Join(",", steps));
        Check(Vector2.Distance(game.Size, view.ActualSize) < 1, "it's laid out to the panel's size",
            $"{game.Size} vs {view.ActualSize}");
        Vector4 pixel = PixelAt(view, V.Center(button) * game.Scale);
        Check(pixel.X > 0.7f && pixel.Y < 0.35f && pixel.Z < 0.35f, "its button is drawn red on the Game panel's image",
            pixel.ToString());
        V.Save(shell.Main.Surface, _capture);
        // The theme gives its "Press" no font and the engine has none (ADR 0168): said once in the Log.
        string log = shell.LogPanel is { } panel ? string.Join("\n", panel.Lines) : "";
        int said = log.Split('\n').Count(line => line.Contains("has text but no font", StringComparison.Ordinal));
        Check(said == 1, "text without a font is said once in the Log", said.ToString(System.Globalization.CultureInfo.InvariantCulture));

        // A click in the panel, in the window's pixels, reaches the button.
        Check(view.HasInput, "the Game panel has the input after Play");
        Vector2 origin = new(view.Bounds.X * game.Scale, view.Bounds.Y * game.Scale);
        Vector2 at = origin + V.Center(button) * game.Scale;
        Click(game, shell.Main.Window, at);
        Check(clicks == 1, "a click in the panel presses the game's button", clicks.ToString());
        Click(game, shell.Main.Window, V.Center(button) * game.Scale);
        Check(clicks == 1, "a click at the button's place in the window, outside it in the panel, doesn't");

        // Without the panel's input, the game's UI takes none.
        view.TakeInput(false);
        yield return 2;
        Click(game, shell.Main.Window, at);
        Check(clicks == 1, "with the input back in the editor, the click doesn't reach the game");
        view.TakeInput(true);
        yield return 2;

        // The theme's file changed: the root restyles.
        game.ProcessInput([V.Motion(origin + new Vector2(2)) with { Window = shell.Main.Window }]); // off the button
        File.WriteAllText(stylePath, Style(Blue));
        shell.RefreshAssets();
        yield return 2;
        // The button's colour transition runs out first.
        for (int frame = 0; frame < 120 && game.IsAnimating; ++frame)
        {
            yield return 1;
        }
        yield return 2;
        pixel = PixelAt(view, V.Center(button) * game.Scale);
        Check(pixel.Z > 0.7f && pixel.X < 0.35f, "the changed theme restyles the game's UI", pixel.ToString());

        // Stop: cleared, its step gone.
        shell.Stop();
        yield return 2;
        Check(!GameUI.IsActive, "Stop ends the game's UI");
        Check(game.Content is null, "Stop clears its content");
        Check(!RenderSchedule.Default.StepNames.Contains("UI"), "Stop takes its step out of the schedule");
    }

    private static void Click(UIRoot root, WindowHandle window, Vector2 at) =>
        root.ProcessInput([V.Motion(at) with { Window = window }, V.Button(at, true) with { Window = window },
            V.Button(at, false) with { Window = window }]);

    // The Game panel's image at a pixel, as 0..1 RGBA.
    private static Vector4 PixelAt(GameView view, Vector2 at)
    {
        Render.Api.SurfaceTexture(view.Surface, out TextureHandle texture);
        TextureSize size = Render.Api.TextureSize(texture);
        byte[] bgra = new byte[size.Width * size.Height * 4];
        Render.Api.ReadSurfacePixels(view.Surface, bgra);
        int x = Math.Clamp((int)at.X, 0, (int)size.Width - 1), y = Math.Clamp((int)at.Y, 0, (int)size.Height - 1);
        int i = (y * (int)size.Width + x) * 4;
        return new Vector4(bgra[i + 2], bgra[i + 1], bgra[i], bgra[i + 3]) / 255f;
    }

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"GameUIChecks: FAILED: {what} {detail}");
        }
    }
}
