using Crucible.Animation;
using Crucible.Ecs;
using Crucible.Editor;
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
    private const string EditTitle = "Edit Particle Effect";

    /// <summary>The running plugin's editing (the checks drive it); null while it isn't running.</summary>
    internal static EffectsEditing? Current { get; private set; }

    public override void Start(EditorContext editor)
    {
        EffectsEditing editing = new(editor);
        Current = editing;
        editor.Workspaces.Add(WorkspaceId, "Particle Effect", () => new ParticleEffectWorkspace(editing));
        editor.Assets.AddOpener(WorkspaceId, EditTitle, [ParticlesImporter.FileExtension], asset => editing.Open(asset.Id));
        editor.Assets.AddCreate("Particle Effect", (folder, _) => editing.Create(folder));
        editor.Assets.Reimported += editing.Reimported;
        editor.Assets.Changed += editing.AssetsChanged;
        editor.Scene.AddOpener<ParticleEffect>(WorkspaceId, EditTitle, editing.Open);
        editor.Scene.AddCreate("3D/Particle Effect", editing.CreateEntity);
        editor.Scene.AddIcon<ParticleEffect>();
        editor.Scene.AddGizmo<ParticleEffect>(editing.DrawShapes);
        editor.Scene.AddViewportControls<ParticleEffect>(editing.Controls);
        editor.Scene.AddOverlay(_ => editing.Step());
        editor.Inspector.AddComponentDrawer(() => new RibbonDrawer());
        editor.Inspector.AddWarning<Ribbon>((world, entity) =>
            world.Read<Ribbon>(entity).Material.IsNone ? "A Ribbon needs a Material to show" : null);
        editor.Inspector.AddWarning<Ribbon>((world, entity) => world.Read<Ribbon>(entity).Window != 0 && !HasAnimator(world, entity)
            ? "A Ribbon with a Window needs an Animator on its entity or above it" : null);
        editor.Commands.Add(new Command("Particles.PlayEffects", "Play Effects", () => editing.PlaysAll = !editing.PlaysAll)
        {
            IsChecked = () => editing.PlaysAll,
        }, "View");
    }

    public override void Stop() => Current = null;

    // On it or above it, where a ribbon's window is looked for.
    private static bool HasAnimator(World world, Entity entity)
    {
        for (Entity at = entity; !at.IsNull; at = world.ParentOf(at))
        {
            if (world.Has(at, Components.Of<Animator>()))
            {
                return true;
            }
        }
        return false;
    }
}
