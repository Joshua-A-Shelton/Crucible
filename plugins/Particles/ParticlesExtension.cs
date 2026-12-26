using Crucible.Animation;
using Crucible.Ecs;
using Crucible.Editor;
using Crucible.Render2D;
using Crucible.UI;

namespace Crucible.Particles.Editor;

/// <summary>
/// The official plugin Particles' part of the editor (ADR 0185): an effect's
/// tab, opened from its file or an entity playing it; effects playing in the
/// scene as it's edited, with their controls, shapes, and icon; and those
/// playing anywhere going on with what was changed.
/// </summary>
public sealed class ParticlesExtension : EditorExtension
{
    internal const string WorkspaceId = "ParticleEffect";
    internal const string WorkspaceId2D = "ParticleEffect2D";
    private const string EditTitle = "Edit Particle Effect";
    private const string EditTitle2D = "Edit Particle Effect 2D";

    /// <summary>The running plugin's editing (the checks drive it); null while it isn't running.</summary>
    internal static EffectsEditing? Current { get; private set; }

    public override void Start(EditorContext editor)
    {
        EffectsEditing editing = new(editor);
        Current = editing;
        editor.Workspaces.Add(WorkspaceId, "Particle Effect", () => new ParticleEffectWorkspace(editing, is2D: false));
        editor.Workspaces.Add(WorkspaceId2D, "Particle Effect 2D", () => new ParticleEffectWorkspace(editing, is2D: true));
        editor.Assets.AddOpener(WorkspaceId, EditTitle, [ParticlesImporter.FileExtension], asset => editing.Open(asset.Id, is2D: false));
        editor.Assets.AddOpener(WorkspaceId2D, EditTitle2D, [Particles2DImporter.FileExtension], asset => editing.Open(asset.Id, is2D: true));
        editor.Assets.AddCreate("Particle Effect", "New Particle Effect" + ParticlesImporter.FileExtension, path => editing.Create(path, is2D: false));
        editor.Assets.AddCreate("Particle Effect 2D", "New Particle Effect 2D" + Particles2DImporter.FileExtension, path => editing.Create(path, is2D: true));
        editor.Assets.Reimported += editing.Reimported;
        editor.Assets.Changed += editing.AssetsChanged;
        editor.Scene.AddOpener<ParticleEffect>(WorkspaceId, EditTitle, editing.Open);
        editor.Scene.AddCreate("3D/Particle Effect", editing.CreateEntity);
        editor.Scene.AddIcon<ParticleEffect>();
        editor.Scene.AddGizmo<ParticleEffect>(editing.DrawShapes);
        editor.Scene.AddViewportControls<ParticleEffect>(editing.Controls);
        editor.Scene.AddOpener<ParticleEffect2D>(WorkspaceId2D, EditTitle2D, editing.Open);
        editor.Scene.AddCreate("2D/Particle Effect", editing.CreateEntity2D);
        editor.Scene.AddIcon<ParticleEffect2D>();
        editor.Scene.AddGizmo<ParticleEffect2D>(editing.DrawShapes2D);
        editor.Scene.AddViewportControls<ParticleEffect2D>(editing.Controls);
        editor.Scene.AddOverlay(_ => editing.Step());
        editor.Inspector.AddComponentDrawer(() => new RibbonDrawer());
        editor.Inspector.AddWarning<Ribbon>((world, entity) =>
            world.Read<Ribbon>(entity).Material.IsNone ? "A Ribbon needs a Material to show" : null);
        editor.Inspector.AddWarning<Ribbon>((world, entity) => world.Read<Ribbon>(entity).AnimationWindow != 0 && !HasAnimator(world, entity)
            ? "A Ribbon with an Animation Window needs an Animator on its entity or above it" : null);
        editor.Inspector.AddComponentDrawer(() => new Ribbon2DDrawer());
        editor.Inspector.AddComponentDrawer(() => new ParticleEffect2DDrawer());
        editor.Inspector.AddWarning<Ribbon2D>((world, entity) =>
            world.Read<Ribbon2D>(entity).AnimationWindow != 0 && !HasAnimator(world, entity) && !HasOnOrAbove(world, entity, Components.Of<SpriteAnimator>())
                ? "A Ribbon2D with an Animation Window needs a SpriteAnimator or Animator on its entity or above it" : null);
        editor.Commands.Add(new Command("Particles.PlayEffects", "Play Effects", () => editing.PlaysAll = !editing.PlaysAll)
        {
            IsChecked = () => editing.PlaysAll,
        }, "View");
    }

    public override void Stop() => Current = null;

    // On it or above it, where a ribbon's window is looked for.
    private static bool HasAnimator(World world, Entity entity) => HasOnOrAbove(world, entity, Components.Of<Animator>());

    private static bool HasOnOrAbove(World world, Entity entity, ComponentId component)
    {
        for (Entity at = entity; !at.IsNull; at = world.ParentOf(at))
        {
            if (world.Has(at, component))
            {
                return true;
            }
        }
        return false;
    }
}
