using System.Numerics;
using Crucible.Ecs;
using Crucible.Render2D;
using Crucible.Scenes;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>Create > 2D's lights (ADR 0113).</summary>
public enum Light2DKind
{
    Point,
    Spot,
    Ambient,
}

// 2D lights in the editor (ADR 0113): made from the hierarchy's Create > 2D.
// (A selected one's range and cone are the Lights2D plugin's, ADR 0139.)
internal sealed partial class Shell
{
    /// <summary>A 2D light entity under <paramref name="parent"/> (or at the top), selected.</summary>
    public Entity CreateLight2D(Entity parent, Light2DKind kind)
    {
        if (!_context.HasWorld)
        {
            return Entity.Null;
        }
        Entity entity = World.CreateEntity();
        World.Set(entity, Transform2D.Identity);
        World.Set(entity, new SceneEntityId { Value = SceneIds.NewId() });
        string name;
        switch (kind)
        {
            case Light2DKind.Point:
                World.Set(entity, new PointLight2D());
                name = "Point Light";
                break;
            case Light2DKind.Spot:
                World.Set(entity, new SpotLight2D());
                name = "Spot Light";
                break;
            default:
                World.Set(entity, new AmbientLight2D());
                name = "Ambient Light";
                break;
        }
        World.SetManaged(entity, new EntityName { Value = name });
        if (HasLive(parent))
        {
            World.SetParent(entity, parent);
        }
        RecordCreated($"Create {name}", entity);
        Selection.Selected = entity;
        return entity;
    }
}
