using System.Numerics;
using Crucible.Animation;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Render2D;
using Crucible.Scenes;
using H = Crucible.Editor.HierarchyChecks;
using V = Crucible.Editor.ViewportChecks;

namespace Crucible.Editor;

/// <summary>
/// Animation in the editor's scene checking itself (ADR 0161), for CTest's
/// launcher.jit.animation-preview: run with the Walker's project, the
/// Crossing sample's (<c>--game-arg crossing-project=&lt;file&gt;</c>), and
/// <c>--game-arg check-animation-preview=&lt;folder&gt;</c>. On copies: the
/// Walker's Inspector strip plays its state machine, then a chosen clip in
/// its place, paused and scrubbed, without moving the entity, adding an
/// undo step, or changing what the scene saves; selecting away puts it back
/// in its first pose, and Play ends it. Then Crossing's hero, a sprite, the
/// same way. The window is saved as animation-preview.png.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class AnimationPreviewChecks : GameSystem
{
    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";
    private string _crossing = "";

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-animation-preview", out string? folder) ||
            !context.GameArguments.TryGetValue("crossing-project", out string? crossing))
        {
            Enabled = false;
            return;
        }
        _folder = folder;
        _crossing = Path.GetFullPath(crossing);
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
            ? $"AnimationPreviewChecks: all {_checks} checks passed"
            : $"AnimationPreviewChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        AssetChecks.OpenCopy(shell, Path.Combine(Path.GetFullPath(_folder), "animation-preview-walker"),
            Path.Combine("Assets", "Scenes", "Walk.crscene"));
        shell.RestoreLayout(null);
        yield return 3;

        // The Walker: a state machine with root motion.
        World world = shell.World;
        Entity walker = SceneIds.Of(world).Entities.FirstOrDefault(entity =>
            shell.LabelOf(entity) == "Walker" && world.Has(entity, Components.Of<Animator>()));
        Check(!walker.IsNull, "the scene's Walker has an Animator");
        if (walker.IsNull)
        {
            yield break;
        }
        shell.Selection.Set([walker]);
        yield return 3;
        AnimationPreviewStrip? strip = Strip(shell, "Crucible.Animation.Animator");
        Check(strip is not null && strip.ClipNames.Count > 1 && strip.ClipNames[0] == "Its own",
            "the Animator's section has a preview strip, its own first, then its model's clips",
            strip is null ? "no strip" : string.Join(", ", strip.ClipNames));
        if (strip is null)
        {
            yield break;
        }
        int[] bones = [.. (shell.Database?.BoneNamesOf(world.Read<Animator>(walker).Skeleton) ?? []).Select(name => Animator.FindBone(world, walker, name))];
        // The first pose, once it's posed.
        long started = Environment.TickCount64;
        while (Environment.TickCount64 - started < 15000 && Pose(world, walker, bones).All(matrix => matrix == Matrix4x4.Identity))
        {
            yield return 1;
        }
        Matrix4x4[] first = Pose(world, walker, bones);
        LocalTransform placed = world.Read<LocalTransform>(walker);
        byte[] saved = Scene.Save(world, shell.SceneId, shell.Prefabs);
        int undos = shell.History.UndoCount;

        // By clicks, as by hand: a clip chosen from the strip's list, then Play.
        strip.ClipChoice.Focus();
        yield return 1;
        V.Click(strip.ClipChoice.Root!, V.Center(strip.ClipChoice));
        yield return 2;
        Crucible.UI.Label? item = H.Descendants(strip.ClipChoice.Popup).OfType<Crucible.UI.Label>().FirstOrDefault(label => label.Text == strip.ClipNames[^1]);
        if (item is not null)
        {
            V.Click(item.Root!, V.Center(item));
        }
        yield return 2;
        V.Click(strip.PlayButton.Root!, V.Center(strip.PlayButton));
        yield return 10;
        Check(shell.IsPreviewing(walker) && !shell.PreviewedClip.IsNone && Animator.CurrentState(world, walker) == -1,
            $"a clip clicked in the list ({strip.ClipNames[^1]}) plays when Play is clicked", $"state {Animator.CurrentState(world, walker)}");
        strip.Choose(0);
        shell.EndScenePreview();
        yield return 3;
        strip.PlayOrPause();
        strip.Choose(0);
        started = Environment.TickCount64;
        while (Environment.TickCount64 - started < 15000 && shell.PreviewTime <= 0.2f)
        {
            yield return 1;
        }
        Matrix4x4[] moving = Pose(world, walker, bones);
        Check(shell.IsPreviewing(walker) && shell.PreviewTime > 0.2f && shell.PreviewLength > 0 && Animator.CurrentState(world, walker) >= 0,
            "Play runs its state machine", $"{shell.PreviewTime} of {shell.PreviewLength}, state {Animator.CurrentState(world, walker)}");
        Check(!Near(moving, first), "and the Walker moves from its first pose", $"{bones.Length} bones");
        Check(world.Read<LocalTransform>(walker).Position == placed.Position, "its root motion doesn't move it",
            $"{placed.Position} then {world.Read<LocalTransform>(walker).Position}");
        V.Save(shell.Main.Surface, Path.Combine(_folder, "animation-preview.png"));
        Check(strip.TimeText.StartsWith("Idle ", StringComparison.Ordinal) || strip.TimeText.StartsWith("Walk ", StringComparison.Ordinal),
            "the time names the state playing", strip.TimeText);
        ComponentSection? section = Section(shell, "Crucible.Animation.Animator");
        Check(section is not null && H.Descendants(section).OfType<Crucible.UI.Label>().Any(label =>
                label.Text == "Not played: the state machine chooses" && label.Visibility == Crucible.UI.Visibility.Visible),
            "the Animator's Clip field is noted as not played while a state machine is set");

        // The Animator's own Clip field, changed while previewing: the preview plays it.
        Animator own = world.Read<Animator>(walker);
        AssetId swing = shell.Database?.SubAssetsOf(own.Skeleton).FirstOrDefault(clip => clip.SubAssetName == "Swing")?.Id ?? AssetId.None;
        world.Set(walker, own with { Clip = swing });
        yield return 3;
        Check(!swing.IsNone && shell.PreviewedClip == swing && Animator.CurrentState(world, walker) == -1 && strip.ClipChoice.SelectedOption == "Swing",
            "changing the Animator's Clip field plays that clip in the preview", $"swing {swing}, previewing {shell.IsPreviewing(walker)}, {shell.PreviewedClip} {strip.ClipChoice.SelectedOption}, field {world.Read<Animator>(walker).Clip}");
        world.Set(walker, own);
        yield return 3;
        Check(shell.PreviewedClip.IsNone && Animator.CurrentState(world, walker) >= 0 && strip.ClipChoice.SelectedIndex == 0,
            "and setting it back to None plays its own again");

        // A clip in place of its state machine.
        strip.Choose(1);
        yield return 2;
        started = Environment.TickCount64;
        while (Environment.TickCount64 - started < 15000 && shell.PreviewTime <= 0.1f)
        {
            yield return 1;
        }
        Check(shell.PreviewedClip != AssetId.None && Animator.CurrentState(world, walker) == -1 && shell.PreviewTime > 0.1f,
            $"a chosen clip ({strip.ClipNames[1]}) plays in place of the state machine", $"state {Animator.CurrentState(world, walker)}");
        Check(world.Read<Animator>(walker).Clip.IsNone && !world.Read<Animator>(walker).StateMachine.IsNone,
            "and the Animator is left as it is");

        // Paused, then scrubbed.
        strip.PlayOrPause();
        yield return 2;
        float held = shell.PreviewTime;
        yield return 5;
        Check(!shell.ScenePreviewClock.IsRunning && shell.PreviewTime == held, "Pause holds it", $"{held} then {shell.PreviewTime}");
        strip.Scrub(0.5f);
        yield return 2;
        Check(MathF.Abs(shell.PreviewTime - 0.5f * shell.PreviewLength) < 0.01f, "scrubbing moves it",
            $"{shell.PreviewTime} of {shell.PreviewLength}");

        // Nothing of it in the scene.
        Check(shell.History.UndoCount == undos && !shell.IsDirty, "the preview adds no undo step and no unsaved change");
        Check(Scene.Save(world, shell.SceneId, shell.Prefabs).AsSpan().SequenceEqual(saved), "the scene saves as it was");

        // Selecting away ends it: its first pose again.
        shell.Selection.Set([]);
        yield return 4;
        Check(!shell.IsPreviewing(walker) && Near(Pose(world, walker, bones), first),
            "selecting away ends it, the Walker back in its first pose");

        // Play ends it too.
        shell.Selection.Set([walker]);
        yield return 3;
        strip = Strip(shell, "Crucible.Animation.Animator");
        strip?.PlayOrPause();
        yield return 5;
        Check(shell.IsPreviewing(walker), "previewed again");
        shell.Play();
        yield return 3;
        Check(!shell.IsPreviewing(walker) && shell.PreviewedEntity.IsNull, "Play ends it");
        shell.Stop();
        yield return 5;
        Check(Scene.Save(shell.World, shell.SceneId, shell.Prefabs).AsSpan().SequenceEqual(saved), "and the scene is as it was after Stop");

        // Crossing's hero: a sprite.
        string copy = Path.Combine(Path.GetFullPath(_folder), "animation-preview-crossing");
        if (Directory.Exists(copy))
        {
            Directory.Delete(copy, recursive: true);
        }
        AssetChecks.CopyProject(Path.GetDirectoryName(_crossing) ?? "", copy);
        shell.OpenProject(Path.Combine(copy, Path.GetFileName(_crossing)));
        shell.OpenScene(Path.Combine(copy, "Assets", "Scenes", "Crossing.crscene"));
        yield return 3;
        world = shell.World;
        Entity hero = SceneIds.Of(world).Entities.FirstOrDefault(entity =>
            shell.LabelOf(entity) == "Hero" && world.Has(entity, Components.Of<SpriteAnimator>()));
        Check(!hero.IsNull, "Crossing's hero has a SpriteAnimator");
        if (hero.IsNull)
        {
            yield break;
        }
        shell.Selection.Set([hero]);
        yield return 3;
        strip = Strip(shell, "Crucible.Render2D.SpriteAnimator");
        Check(strip is not null && strip.ClipNames.Count > 1, "the SpriteAnimator's section has one, with its sheet's clips",
            strip is null ? "no strip" : string.Join(", ", strip.ClipNames));
        if (strip is null)
        {
            yield break;
        }
        Sprite authored = world.Read<Sprite>(hero);
        saved = Scene.Save(world, shell.SceneId, shell.Prefabs);
        // A clip other than its own (its own may be one frame, standing).
        strip.Choose(strip.ClipNames.Count - 1);
        strip.PlayOrPause();
        started = Environment.TickCount64;
        while (Environment.TickCount64 - started < 30000 && (shell.PreviewLength <= 0 || shell.PreviewTime <= 0))
        {
            yield return 1;
        }
        Check(shell.IsPreviewing(hero) && shell.PreviewLength > 0 && shell.PreviewTime > 0, $"the hero plays {strip.ClipNames[^1]}",
            $"{shell.PreviewTime} of {shell.PreviewLength}");
        // Scrubbed to each moment, its frame shown as the views draw it.
        bool changes = false;
        for (int i = 1; i <= 8 && !changes; ++i)
        {
            strip.Scrub(i / 8.0f - 0.01f);
            Animation.Api.AdvancePreview(world.Live, hero, 0, 0);
            Sprite shown = world.Read<Sprite>(hero);
            changes = shown.Region.X != authored.Region.X || shown.Region.Y != authored.Region.Y;
            world.Set(hero, authored);
        }
        Check(changes, "its frames are shown on its Sprite as the views draw");
        yield return 3;
        Sprite between = world.Read<Sprite>(hero);
        Check(between.Region.X == authored.Region.X && between.Region.Y == authored.Region.Y && between.Texture == authored.Texture,
            "and between draws its Sprite is as authored");
        Check(Scene.Save(world, shell.SceneId, shell.Prefabs).AsSpan().SequenceEqual(saved) && !shell.IsDirty,
            "the scene saves as it was");
        shell.Selection.Set([]);
        yield return 3;
        Check(!shell.IsPreviewing(hero), "selecting away ends it");
    }

    // The Inspector's section for a component of the selected entity, and its strip.
    private static ComponentSection? Section(Shell shell, string component) =>
        shell.Windows.SelectMany(window => window.DockSpace.Panels).OfType<InspectorPanel>().FirstOrDefault()?
            .Sections.FirstOrDefault(section => section.Component == component);

    private static AnimationPreviewStrip? Strip(Shell shell, string component) => Section(shell, component)?.Preview;

    // Every bone's place in the model, as posed.
    private static Matrix4x4[] Pose(World world, Entity entity, int[] bones) =>
        [.. bones.Select(bone => Animator.BoneModelTransform(world, entity, bone))];

    private static bool Near(Matrix4x4[] a, Matrix4x4[] b) => a.Length == b.Length && a.Zip(b).All(pair => Near(pair.First, pair.Second));

    private static bool Near(Matrix4x4 a, Matrix4x4 b)
    {
        for (int r = 0; r < 4; ++r)
        {
            for (int c = 0; c < 4; ++c)
            {
                if (MathF.Abs(a[r, c] - b[r, c]) > 1e-4f)
                {
                    return false;
                }
            }
        }
        return true;
    }

    private void Check(bool condition, string what, string detail = "")
    {
        ++_checks;
        if (!condition)
        {
            ++_failures;
            Console.WriteLine($"AnimationPreviewChecks: FAILED: {what} {detail}");
        }
    }
}
