using Crucible.Editor;
using Crucible.Loop;
using V = Crucible.Editor.ViewportChecks;

namespace Crucible.Particles.Editor;

/// <summary>
/// The Particles plugin playing in the editor (ADR 0185), for CTest's
/// launcher.jit.particle-effects: run with the EffectsBench sample's project
/// and <c>--game-arg check-particle-effects=&lt;folder&gt;</c>. On a copy of
/// it: Play makes and draws particles, Pause holds them, an effect changed
/// on disk starts over with the change, and Stop leaves none. The window is
/// saved as particle-effects.png. Shipped beside the official plugin.
/// </summary>
internal sealed class ParticlesChecks : OfficialPluginChecks
{
    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";

    public override void Start(Shell shell, FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-particle-effects", out string? folder))
        {
            return;
        }
        _folder = folder;
        _script = Script(shell).GetEnumerator();
        _wait = 3;
    }

    public override void Run(Shell shell, FrameContext context)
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
            ? $"ParticlesChecks: all {_checks} checks passed"
            : $"ParticlesChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script(Shell shell)
    {
        string source = Path.GetDirectoryName(AssetChecks.SourceProjectFile(shell)) ?? "";
        string copy = Path.Combine(Path.GetFullPath(_folder), "particle-effects-project");
        if (Directory.Exists(copy))
        {
            Directory.Delete(copy, recursive: true);
        }
        AssetChecks.CopyProject(source, copy, AssetChecks.IsWarm(shell));
        shell.OpenProject(Path.Combine(copy, Path.GetFileName(AssetChecks.SourceProjectFile(shell))));
        shell.OpenScene(Path.Combine(copy, "Assets", "Scenes", "Effects.crscene"));
        shell.RestoreLayout(null);
        yield return 5;
        Check(Alive == 0, "nothing plays while editing", $"{Alive} particles");

        // 2,000: ten campfires, two rains, and sparks played by call.
        shell.Commands.Find("Play.Toggle")!.Execute();
        foreach (int frame in Until(() => Alive > 1500))
        {
            yield return frame;
        }
        ParticleStats playing = Api.ParticleStats();
        Check(shell.IsPlaying && playing.Particles > 1000, "Play makes particles", $"{playing.Particles}");
        Check(playing.Effects > 12, "on entities and by call", $"{playing.Effects} effects");
        Check(playing.Batches > 0, "and the Game panel draws them", $"{playing.Batches} batches");
        V.Save(shell.Main.Surface, Path.Combine(_folder, "particle-effects.png"));

        shell.Pause(true);
        yield return 3;
        uint held = Alive;
        long since = Environment.TickCount64;
        while (Environment.TickCount64 - since < 300)
        {
            yield return 1;
        }
        Check(held > 1000 && Alive == held && Api.ParticleStats().Batches > 0, "Pause holds them, still drawn", $"{held}, then {Alive}");
        shell.Pause(false);
        yield return 3;

        // Rain that stopped raining: 800 fewer.
        string rain = Path.Combine(copy, "Assets", "Effects", "Rain.crparticles");
        uint before = Alive;
        File.WriteAllText(rain, File.ReadAllText(rain).Replace("\"Rate\": 444", "\"Rate\": 0", StringComparison.Ordinal));
        foreach (int frame in Until(() => Alive + 300 < before))
        {
            yield return frame;
        }
        Check(Alive + 300 < before && Alive > 100, "an effect changed on disk starts over with the change", $"{before}, then {Alive}");

        shell.Commands.Find("Play.Toggle")!.Execute();
        yield return 5;
        Check(!shell.IsPlaying && Alive == 0 && Api.ParticleStats().Effects == 0, "Stop leaves none", $"{Alive} particles");
    }

    private static uint Alive => Api.ParticleStats().Particles;

    // Frames until something is so, ten seconds at most.
    private static IEnumerable<int> Until(Func<bool> so)
    {
        long since = Environment.TickCount64;
        while (!so() && Environment.TickCount64 - since < 10000)
        {
            yield return 1;
        }
    }

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"ParticlesChecks: FAILED: {what} {detail}");
        }
    }
}
