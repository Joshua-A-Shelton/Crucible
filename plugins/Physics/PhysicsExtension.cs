using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Editor;

namespace Crucible.Physics.Editor;

/// <summary>
/// The official plugin Physics' editor part (ADR 0156): View > Colliders'
/// and View > Queries' 3D overlay, the Mesh and Convex colliders'
/// missing-collision notice, warnings on bodies without a collider and
/// entities with more than one (ADR 0157),
/// and a model's Generate Collision in the Assets menu (ADR 0087), and a
/// model's collision data read again once it's reimported (ADR 0086). Its import extension, Generate Collision, is
/// <see cref="CollisionExtension"/>. Only the editor's public API.
/// </summary>
public sealed class PhysicsExtension : EditorExtension
{
    public override void Start(EditorContext editor)
    {
        editor.Scene.AddOverlay(world =>
        {
            if (editor.Scene.ShowsColliders)
            {
                Physics.DrawColliders(world, editor.Scene.ColliderColor);
            }
            // Box3D keeps the frame's queries only while they're shown.
            Api.RecordQueries(editor.Scene.ShowsQueries);
            if (editor.Scene.ShowsQueries)
            {
                Api.DrawQueries(editor.Scene.QueryMissedColor, editor.Scene.QueryHitColor);
            }
        });
        editor.Inspector.AddComponentDrawer(() =>
            new ColliderDrawer<MeshCollider>(editor, ShapeKind.Mesh, MeshCollider.SerializedFields));
        editor.Inspector.AddComponentDrawer(() =>
            new ColliderDrawer<ConvexCollider>(editor, ShapeKind.Convex, ConvexCollider.SerializedFields));
        // A body needs a collider; an entity has one (ADR 0157).
        editor.Inspector.AddWarning<RigidBody>((world, entity) =>
            Physics.CollidersOf(world, entity).Count == 0 ? "A RigidBody needs a collider on its entity" : null);
        editor.Inspector.AddWarning<BoxCollider>(MoreThanOne);
        editor.Inspector.AddWarning<SphereCollider>(MoreThanOne);
        editor.Inspector.AddWarning<CapsuleCollider>(MoreThanOne);
        editor.Inspector.AddWarning<ConvexCollider>(MoreThanOne);
        editor.Inspector.AddWarning<MeshCollider>(MoreThanOne);
        // A model's Generate Collision, applied and reimported at once.
        foreach (string kind in Enum.GetNames<CollisionImport>())
        {
            editor.Assets.AddMenuItem($"Generate Collision/{kind}",
                asset => GeneratedCollision(editor, asset.Id) is not null,
                asset => GenerateCollision(editor, asset.Id, kind),
                asset => GeneratedCollision(editor, asset.Id) == kind);
        }
        editor.Assets.Reimported += asset => Api.ReloadCollisionAsset(asset);
    }

    public override void Stop() => Api.RecordQueries(false);

    private static string? MoreThanOne(Ecs.World world, Ecs.Entity entity) =>
        Physics.CollidersOf(world, entity) is { Count: > 1 } colliders
            ? $"This entity has more than one collider; physics uses the {colliders[0].Name}"
            : null;

    /// <summary>A model's Generate Collision ("None", "Mesh", "Convex"); null for an asset that isn't a model.</summary>
    internal static string? GeneratedCollision(EditorContext editor, AssetId model) =>
        editor.Assets.Database?.SettingsOf(model)?["Extensions"]?[CollisionExtension.ExtensionName] is JsonObject physics
            ? physics["Collision"]?.GetValue<string>() ?? nameof(CollisionImport.None)
            : null;

    /// <summary>Sets a model's Generate Collision and imports it again.</summary>
    internal static void GenerateCollision(EditorContext editor, AssetId model, string kind)
    {
        if (editor.Assets.Database?.SettingsOf(model) is not { } settings)
        {
            return;
        }
        JsonObject extensions = settings["Extensions"] as JsonObject ?? [];
        JsonObject physics = extensions[CollisionExtension.ExtensionName] as JsonObject ?? [];
        physics["Collision"] = kind;
        extensions[CollisionExtension.ExtensionName] = physics;
        settings["Extensions"] = extensions;
        editor.Assets.ApplySettings(model, settings);
    }
}
