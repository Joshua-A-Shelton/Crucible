using Crucible.Assets;
using Crucible.Loop;
using Crucible.UI;
using H = Crucible.Editor.HierarchyChecks;
using V = Crucible.Editor.ViewportChecks;

namespace Crucible.Editor;

/// <summary>
/// Importing while frames go on checking itself (ADR 0194), for CTest's
/// launcher.jit.importing: run with
/// <c>--game-arg check-importing=&lt;folder&gt;</c> on a project there with
/// nothing imported. The project opens once its assets are imported on a
/// thread of their own, frames running and a window telling how it goes; a
/// file changed, and one imported again, go the same way, unseen when quick.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class ImportingChecks : GameSystem
{
    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-importing", out string? folder))
        {
            Enabled = false;
            return;
        }
        _folder = Path.GetFullPath(folder);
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
        Console.WriteLine(_failures == 0
            ? $"ImportingChecks: all {_checks} checks passed"
            : $"ImportingChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        shell.ImportsFirst = true;
        // Textures big enough to take a while on any machine.
        string root = Path.Combine(_folder, "importing-project");
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
        string assets = Path.Combine(root, "Assets");
        Directory.CreateDirectory(assets);
        string file = Path.Combine(root, "Importing.crproject");
        File.WriteAllText(file, """{ "Name": "Importing", "Official": [], "Plugins": 3 }""");
        const int textures = 12;
        for (int i = 0; i < textures; ++i)
        {
            File.WriteAllBytes(Path.Combine(assets, $"Noise{i:00}.tga"), Noise(512, i));
        }

        bool opened = false;
        shell.OpenProjectImportedFirst(file, () => opened = true);
        Check(!opened && shell.Project?.Name != "Importing", "what was there stays while the assets import");
        int frames = 0, shown = 0;
        float last = -1;
        bool rises = true, dimmed = true;
        // The faded page's pixels, down its left and right edges, in every
        // frame: the frame's pulsing clear must not come through (ADR 0194).
        byte[] bgra = new byte[V.Width * V.Height * 4];
        byte[] low = new byte[bgra.Length], high = new byte[bgra.Length];
        Array.Fill(low, (byte)255);
        int read = 0;
        string count = "", path = "";
        while (!opened && frames < 100_000)
        {
            ++frames;
            if (shell.ImportWindow is { } window)
            {
                ++shown;
                rises &= window.Bar.Value >= last;
                last = window.Bar.Value;
                dimmed &= shell.Main.IsDimmed;
                (count, path) = (window.Count, window.File);
                if (shown > 3) // drawn with the window by then
                {
                    Crucible.Render.Api.ReadSurfacePixels(shell.Main.Surface, bgra);
                    if (++read == 1)
                    {
                        V.Save(shell.Main.Surface, Path.Combine(_folder, "importing.png"));
                    }
                    for (int y = 0; y < V.Height; ++y)
                    {
                        foreach (int x in (int[])[2, V.Width / 5, V.Width * 4 / 5, V.Width - 3])
                        {
                            for (int at = (y * V.Width + x) * 4, end = at + 3; at < end; ++at)
                            {
                                low[at] = Math.Min(low[at], bgra[at]);
                                high[at] = Math.Max(high[at], bgra[at]);
                            }
                        }
                    }
                }
                H.Send(shell.Main.Root, H.KeyDown(41, 27));
                rises &= shell.ImportWindow is not null;
            }
            yield return 0;
        }
        Check(opened && shell.Project?.Name == "Importing", "then the project opens", $"after {frames} frames");
        Check(shown > 1, "frames went on with the window up", $"{shown} of {frames}");
        Check(rises && last > 0, "its bar rose, and Escape didn't close it", $"to {last}");
        Check(count.EndsWith($" of {textures}", StringComparison.Ordinal) && path.StartsWith("Noise", StringComparison.Ordinal),
            "it told how many of how many, and which", $"{count}, {path}");
        Check(dimmed && !shell.Main.IsDimmed && shell.ImportWindow is null, "what's behind it was faded, and isn't after");
        int most = low.Zip(high, (from, to) => to - from).Max();
        Check(read > 1 && most <= 2, "nothing moves behind the faded editor", $"by {most} over {read} frames");
        AssetDatabase database = shell.Database!;
        Check(database.Assets.Count(entry => database.ImportedFile(entry.Id) is not null) == textures, "everything is imported");

        // A file changed: imported again, in the same way.
        AssetId first = database.Find("Noise00.tga")!.Id;
        string before = database.ImportedFile(first)!;
        yield return 30;
        File.WriteAllBytes(Path.Combine(assets, "Noise00.tga"), Noise(64, 99));
        bool refreshed = false;
        shell.RefreshImportedFirst(() => refreshed = true);
        Check(!refreshed, "a refresh doesn't hold the frame up");
        for (int i = 0; i < 100_000 && !refreshed; ++i)
        {
            yield return 0;
        }
        Check(refreshed && database.ImportedFile(first) is { } after && after != before, "the changed file is imported");

        // Something needing the assets at once stops it, and still has them.
        for (int i = 0; i < 4; ++i)
        {
            File.WriteAllBytes(Path.Combine(assets, $"Noise{i:00}.tga"), Noise(256, 200 + i));
        }
        refreshed = false;
        shell.RefreshImportedFirst(() => refreshed = true);
        shell.RefreshAssets();
        Check(database.Assets.All(entry => database.ImportedFile(entry.Id) is not null), "a refresh asked for at once has them at once");
        yield return 2;
        Check(refreshed, "and what was waiting follows");
    }

    // Noise, so that compressing it is work.
    private static byte[] Noise(int size, int seed)
    {
        byte[] tga = new byte[18 + size * size * 4];
        new Random(seed).NextBytes(tga.AsSpan(18));
        tga.AsSpan(0, 18).Clear();
        tga[2] = 2; // uncompressed true color
        tga[12] = (byte)size;
        tga[13] = (byte)(size >> 8);
        tga[14] = (byte)size;
        tga[15] = (byte)(size >> 8);
        tga[16] = 32;
        tga[17] = 8;
        return tga;
    }

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"ImportingChecks: FAILED: {what}{(detail.Length > 0 ? $" ({detail})" : "")}");
        }
    }
}
