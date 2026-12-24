using Crucible.Editor;
using Crucible.Loop;

namespace Crucible.Particles.Editor;

/// <summary>Checks as a script over frames, run when the game argument <paramref name="argument"/> gives a folder to work in.</summary>
internal abstract class ScriptedChecks(string argument, string name) : OfficialPluginChecks
{
    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;

    protected string Folder { get; private set; } = "";

    /// <summary>Each step gives how many frames to wait before the next.</summary>
    protected abstract IEnumerable<int> Script(Shell shell);

    public override void Start(Shell shell, FrameContext context)
    {
        if (!context.GameArguments.TryGetValue(argument, out string? folder))
        {
            return;
        }
        Folder = folder;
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
            ? $"{name}: all {_checks} checks passed"
            : $"{name}: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    /// <summary>A copy of the project (EffectsBench) opened with its scene; its folder.</summary>
    protected string OpenCopy(Shell shell, string folder)
    {
        string project = AssetChecks.SourceProjectFile(shell);
        string copy = Path.Combine(Path.GetFullPath(Folder), folder);
        if (Directory.Exists(copy))
        {
            Directory.Delete(copy, recursive: true);
        }
        AssetChecks.CopyProject(Path.GetDirectoryName(project) ?? "", copy, AssetChecks.IsWarm(shell));
        shell.OpenProject(Path.Combine(copy, Path.GetFileName(project)));
        shell.OpenScene(Path.Combine(copy, "Assets", "Scenes", "Effects.crscene"));
        shell.RestoreLayout(null);
        return copy;
    }

    /// <summary>The game's particles.</summary>
    protected static uint Alive => Api.ParticleStats().Particles;

    /// <summary>Frames until something is so, ten seconds at most.</summary>
    protected static IEnumerable<int> Until(Func<bool> so)
    {
        long since = Environment.TickCount64;
        while (!so() && Environment.TickCount64 - since < 10000)
        {
            yield return 1;
        }
    }

    /// <summary>Frames for so long.</summary>
    protected static IEnumerable<int> For(int milliseconds)
    {
        long since = Environment.TickCount64;
        while (Environment.TickCount64 - since < milliseconds)
        {
            yield return 1;
        }
    }

    protected void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"{name}: FAILED: {what} {detail}");
        }
    }
}
