using Crucible.Editor;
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
internal sealed class ParticlesChecks() : ScriptedChecks("check-particle-effects", "ParticlesChecks")
{
    protected override IEnumerable<int> Script(Shell shell)
    {
        string copy = OpenCopy(shell, "particle-effects-project");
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
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-effects.png"));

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
}
