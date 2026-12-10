using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Editor;

namespace Crucible.Physics.Editor;

/// <summary>
/// The official plugin Physics' editor part (ADR 0156): View > Colliders'
/// and View > Queries' 3D overlay, the Collider's missing-collision notice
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
                Collider.DrawColliders(world, editor.Scene.ColliderColor);
            }
            // Box3D keeps the frame's queries only while they're shown.
            Api.RecordQueries(editor.Scene.ShowsQueries);
            if (editor.Scene.ShowsQueries)
            {
                Api.DrawQueries(editor.Scene.QueryMissedColor, editor.Scene.QueryHitColor);
            }
        });
        editor.Inspector.AddComponentDrawer(() => new ColliderDrawer(editor));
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
