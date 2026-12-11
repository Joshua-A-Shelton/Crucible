using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Render2D;

namespace Crucible.Editor;

/// <summary>
/// Animation in the editor's scene (ADR 0161): the one selected character
/// whose Animator or SpriteAnimator the Inspector's preview strip plays, on
/// a clock of its own, without changing the scene. Only that entity moves,
/// its root motion isn't applied, and a sprite's frame is shown only while
/// the views draw, so saves, undo steps, and the Inspector see the scene as
/// authored. It ends when the selection or document changes, the entity
/// goes, or Play starts: the character is back in its first pose.
/// </summary>
internal sealed partial class Shell
{
    private World? _previewWorld;
    private Sprite? _authoredSprite;

    /// <summary>The entity being previewed; null when none is.</summary>
    internal Entity PreviewedEntity { get; private set; }

    /// <summary>The preview's clock: paused, the strip scrubs it.</summary>
    internal PreviewClock ScenePreviewClock { get; private set; } = new();

    /// <summary>The clip played in place of its own; none plays its own.</summary>
    internal AssetId PreviewedClip { get; private set; }

    /// <summary>The animator's own Clip field as the preview last saw it, to follow a change to it.</summary>
    internal AssetId PreviewFieldClip { get; set; }

    internal bool IsPreviewing(Entity entity) => !PreviewedEntity.IsNull && PreviewedEntity.Value == entity.Value && _previewWorld == World;

    /// <summary>
    /// Starts previewing an entity of the document in front, ending any
    /// other preview; running, or paused to be scrubbed.
    /// </summary>
    internal void StartScenePreview(Entity entity, bool running)
    {
        if (IsPreviewing(entity))
        {
            ScenePreviewClock.IsRunning = running;
            return;
        }
        EndScenePreview();
        if (IsPlaying || !World.IsAlive(entity))
        {
            return;
        }
        _previewWorld = World;
        PreviewedEntity = entity;
        PreviewedClip = AssetId.None;
        PreviewFieldClip = World.Has(entity, Components.Of<Crucible.Animation.Animator>()) ? World.Read<Crucible.Animation.Animator>(entity).Clip
            : World.Has(entity, Components.Of<SpriteAnimator>()) ? World.Read<SpriteAnimator>(entity).Clip
            : AssetId.None;
        ScenePreviewClock = new PreviewClock { IsRunning = running };
    }

    /// <summary>Plays a clip in place of the entity's own (none: its own), from its start.</summary>
    internal void PreviewClip(AssetId clip)
    {
        if (PreviewedEntity.IsNull || _previewWorld is not { } world)
        {
            return;
        }
        PreviewedClip = clip;
        try
        {
            Crucible.Animation.Api.PreviewClip(world.Live, PreviewedEntity, clip);
        }
        catch (CrucibleException)
        {
            // Neither animator: it ends at the next tick.
        }
    }

    /// <summary>Moves the previewed character to a moment, in seconds from the start of what it plays.</summary>
    internal void SetPreviewTime(float seconds)
    {
        if (PreviewedEntity.IsNull || _previewWorld is not { } world)
        {
            return;
        }
        try
        {
            Crucible.Animation.Api.SetPreviewTime(world.Live, PreviewedEntity, seconds);
        }
        catch (CrucibleException)
        {
            // Nothing playing yet (still loading): nothing to scrub.
        }
    }

    internal float PreviewTime => _previewWorld is { } world && !PreviewedEntity.IsNull
        ? Crucible.Animation.Api.PreviewTime(world.Live, PreviewedEntity)
        : 0;

    internal float PreviewLength => _previewWorld is { } world && !PreviewedEntity.IsNull
        ? Crucible.Animation.Api.PreviewLength(world.Live, PreviewedEntity)
        : 0;

    /// <summary>Ends the preview: the character back in its first pose, a sprite's frame as authored.</summary>
    internal void EndScenePreview()
    {
        if (_previewWorld is { } world && !PreviewedEntity.IsNull)
        {
            PutBackPreviewSprite();
            if (world.IsAlive(PreviewedEntity))
            {
                Crucible.Animation.Api.EndPreview(world.Live, PreviewedEntity);
            }
        }
        _previewWorld = null;
        _authoredSprite = null;
        PreviewedEntity = default;
        PreviewedClip = AssetId.None;
    }

    // Each frame, before the views draw: the preview ended if what it shows
    // has changed, else its clock and its one entity moved on (the pose is
    // sampled by the scene's own posing, a sprite's frame set now).
    private void TickScenePreview(double deltaSeconds)
    {
        if (PreviewedEntity.IsNull)
        {
            return;
        }
        Entity entity = PreviewedEntity;
        if (IsPlaying || _previewWorld != World || !World.IsAlive(entity) || Selection.All.Count != 1 || Selection.All[0].Value != entity.Value ||
            !(World.Has(entity, Components.Of<Crucible.Animation.Animator>()) || World.Has(entity, Components.Of<SpriteAnimator>())))
        {
            EndScenePreview();
            return;
        }
        World world = World;
        _authoredSprite = world.Has(entity, Components.Of<SpriteAnimator>()) && world.Has(entity, Components.Of<Sprite>())
            ? world.Read<Sprite>(entity)
            : null;
        float step = ScenePreviewClock.Tick(deltaSeconds, out ulong now);
        try
        {
            Crucible.Animation.Api.AdvancePreview(world.Live, entity, step, now);
        }
        catch (CrucibleException)
        {
            EndScenePreview();
        }
    }

    // After the views have drawn: a sprite's Sprite as authored again.
    private void PutBackPreviewSprite()
    {
        if (_authoredSprite is { } sprite && _previewWorld is { } world && world.IsAlive(PreviewedEntity) &&
            world.Has(PreviewedEntity, Components.Of<Sprite>()))
        {
            world.Set(PreviewedEntity, sprite);
        }
        _authoredSprite = null;
    }
}
