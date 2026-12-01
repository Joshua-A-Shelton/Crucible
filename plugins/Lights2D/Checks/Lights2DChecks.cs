using System.Numerics;
using Crucible.Ecs;
using Crucible.Editor;
using Crucible.Loop;
using Crucible.Render2D;
using V = Crucible.Editor.ViewportChecks;

namespace Crucible.Lights2D.Editor;

/// <summary>
/// The 2D light gizmos checking themselves (ADR 0113, 0139), for CTest's
/// launcher.jit.lights-2d-gizmos: run with the Walker's project and
/// <c>--game-arg check-lights-2d-gizmos=&lt;folder&gt;</c>. On a copy of the
/// project using only this plugin: a selected spot light's cone and a point
/// light's range are drawn over the viewport, under Move and under Rotate
/// alike; nothing is drawn with nothing selected; the window is saved as
/// lights-2d.png with the cone. Shipped beside the official plugin Lights2D.
/// </summary>
internal sealed class Lights2DChecks : OfficialPluginChecks
{
    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";

    public override void Start(Shell shell, FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-lights-2d-gizmos", out string? folder))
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
            ? $"Lights2DChecks: all {_checks} checks passed"
            : $"Lights2DChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script(Shell shell)
    {
        string source = Path.GetDirectoryName(AssetChecks.SourceProjectFile(shell)) ?? "";
        string copy = Path.Combine(Path.GetFullPath(_folder), "lights-2d-gizmos-project");
        if (Directory.Exists(copy))
        {
            Directory.Delete(copy, recursive: true);
        }
        AssetChecks.CopyProject(source, copy, AssetChecks.IsWarm(shell));
        AssetChecks.LeaveOutLocalCode(copy, "Lights2D");
        shell.OpenProject(Path.Combine(copy, Path.GetFileName(AssetChecks.SourceProjectFile(shell))));
        yield return 3;
        shell.NewScene();
        yield return 2;
        if (shell.Windows.SelectMany(window => window.DockSpace.Panels).OfType<ViewportPanel>().FirstOrDefault() is { } viewport)
        {
            viewport.View.Camera.Yaw = 0;
            viewport.View.Camera.Pitch = 0;
            viewport.View.Camera.Pivot = Vector3.Zero;
            viewport.View.Camera.Distance = 8;
        }

        // Nothing selected: nothing drawn.
        shell.Selection.Selected = Entity.Null;
        yield return 2;
        int before = Lights2DExtension.Drawn;
        yield return 3;
        Check(Lights2DExtension.Drawn == before, "nothing selected, no gizmo");

        // A spot light: its cone, under Move and then Rotate.
        Entity spot = shell.CreateLight2D(Entity.Null, Light2DKind.Spot);
        yield return 3;
        Check(shell.World.Has(spot, Components.Of<SpotLight2D>()) && shell.Selection.Selected.Value == spot.Value,
            "Create > 2D > Lights > Spot Light makes it, selected");
        int underMove = Lights2DExtension.Drawn;
        Check(underMove > before, "a selected spot light's cone is drawn under Move");
        V.Save(shell.Main.Surface, Path.Combine(_folder, "lights-2d.png"));
        shell.ActivateTool("Scene.Rotate");
        yield return 3;
        Check(Lights2DExtension.Drawn > underMove, "and under Rotate: whatever tool is on");
        shell.ActivateTool("Scene.Move");

        // A point light: its range.
        Entity point = shell.CreateLight2D(Entity.Null, Light2DKind.Point);
        yield return 2;
        int atPoint = Lights2DExtension.Drawn;
        yield return 3;
        Check(shell.Selection.Selected.Value == point.Value && Lights2DExtension.Drawn > atPoint, "a selected point light's range is drawn");
        shell.Selection.Selected = Entity.Null;
    }

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"Lights2DChecks: FAILED: {what} {detail}");
        }
    }
}
