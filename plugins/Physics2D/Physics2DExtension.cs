using System.Numerics;
using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Assets.Importers;
using Crucible.Editor;
using Crucible.Platform;
using Crucible.Serialization;
using Crucible.UI;

namespace Crucible.Physics2D.Editor;

/// <summary>
/// The official plugin Physics2D's editor part (ADR 0159): View > Colliders'
/// and View > Queries' 2D overlay, warnings on bodies without a 2D collider
/// and entities with more than one, a chain's points read again once it's
/// reimported, and what was the plugin Chains (ADR 0139): Edit Points (P)
/// on a ChainCollider2D's points (ADR 0095, 0121), its button in the
/// collider's Inspector, and Assets' Create > Chain. The chain importer is
/// <see cref="ChainImporter"/>. Only the editor's public API.
/// </summary>
public sealed class Physics2DExtension : EditorExtension
{
    internal const string ToolId = "Scene.EditPoints";

    /// <summary>The running plugin (the checks drive it); null while it isn't running.</summary>
    internal static Physics2DExtension? Current { get; private set; }

    /// <summary>The points being edited.</summary>
    internal ChainHandles? Chains { get; private set; }

    private EditorContext? _editor;

    public override void Start(EditorContext editor)
    {
        _editor = editor;
        Current = this;
        editor.Scene.AddOverlay(world =>
        {
            if (editor.Scene.ShowsColliders)
            {
                Physics2D.DrawColliders(world, editor.Scene.ColliderColor);
            }
            // Box2D keeps the frame's queries only while they're shown.
            Api.RecordQueries2D(editor.Scene.ShowsQueries);
            if (editor.Scene.ShowsQueries)
            {
                Api.DrawQueries2D(editor.Scene.QueryMissedColor, editor.Scene.QueryHitColor);
            }
        });
        // A chain's points, and the Chain colliders made from them (ADR
        // 0095); an Outlines collider's asset likewise (ADR 0138).
        editor.Assets.Reimported += asset => Api.ReloadChainAsset(asset);
        ChainHandles chains = new(editor);
        Chains = chains;
        EditPointsTool tool = new(editor, chains);
        chains.Stopped += tool.Stopped;
        editor.Tools.Add(tool, new Shortcut(KeyModifiers.None, Keycode.P));
        editor.Inspector.AddComponentDrawer(() => new ChainColliderDrawer(editor, chains));
        // A body needs a collider; an entity has one (ADR 0157, 0159).
        editor.Inspector.AddWarning<RigidBody2D>((world, entity) =>
            Physics2D.CollidersOf(world, entity).Count == 0 ? "A RigidBody2D needs a 2D collider on its entity" : null);
        editor.Inspector.AddWarning<BoxCollider2D>(MoreThanOne);
        editor.Inspector.AddWarning<CircleCollider2D>(MoreThanOne);
        editor.Inspector.AddWarning<CapsuleCollider2D>(MoreThanOne);
        editor.Inspector.AddWarning<PolygonCollider2D>(MoreThanOne);
        editor.Inspector.AddWarning<ChainCollider2D>(MoreThanOne);
        editor.Assets.AddCreate("Chain", (folder, _) => CreateChain(folder));
    }

    private static string? MoreThanOne(Ecs.World world, Ecs.Entity entity) =>
        Physics2D.CollidersOf(world, entity) is { Count: > 1 } colliders
            ? $"This entity has more than one 2D collider; physics uses the {colliders[0].Name}"
            : null;

    public override void Stop()
    {
        Api.RecordQueries2D(false);
        Chains?.Stop();
        Chains = null;
        _editor = null;
        if (Current == this)
        {
            Current = null;
        }
    }

    /// <summary>
    /// A new chain in a folder of the Assets folder: "New Chain.crchain"
    /// (numbered if taken), two points of ground solid below, written as one
    /// undo step and imported. Its path; null if it can't be made.
    /// </summary>
    internal string? CreateChain(string folder)
    {
        if (_editor?.Assets.Project is not { } project)
        {
            return null;
        }
        string directory = project.FileOf(folder);
        string name = "New Chain" + ChainImporter.FileExtension;
        for (int n = 2; File.Exists(Path.Combine(directory, name)); ++n)
        {
            name = $"New Chain {n}{ChainImporter.FileExtension}";
        }
        string path = folder.Length == 0 ? name : $"{folder}/{name}";
        string text = ChainHandles.Format(new JsonObject { ["$guid"] = AssetId.New().ToString(), ["Points"] = null, ["Loop"] = false },
            [new Vector2(1, 0), new Vector2(-1, 0)]);
        if (!_editor.Assets.WriteText(path, text, "Create Chain"))
        {
            return null;
        }
        _editor.Log($"Made {path}");
        return path;
    }
}

/// <summary>A ChainCollider2D's Edit Points button, under its Chain field (ADR 0095, 0139, 0159).</summary>
internal sealed class ChainColliderDrawer(EditorContext editor, ChainHandles chains) : Drawer<ChainCollider2D>
{
    private readonly Button _editPoints = new("Edit Points") { HorizontalAlignment = HorizontalAlignment.Start };

    public override UIElement Build(DrawerContext<ChainCollider2D> context)
    {
        StackPanel fields = new() { Spacing = 3 };
        foreach (SerializedField field in ChainCollider2D.SerializedFields)
        {
            if (context.Default(field.Name) is { } editorOfField)
            {
                fields.Add(editorOfField);
            }
            if (field.Name == "Chain")
            {
                _editPoints.Clicked += _ => editor.Tools.Activate(chains.IsEditing ? "Scene.Move" : Physics2DExtension.ToolId);
                fields.Add(_editPoints);
            }
        }
        return fields;
    }

    public override void Update(DrawerContext<ChainCollider2D> context)
    {
        _editPoints.Visibility = chains.CanEdit(context.Entity) ? Visibility.Visible : Visibility.Collapsed;
        _editPoints.Classes.Set("on", chains.IsEditing && chains.Entity.Value == context.Entity.Value);
    }
}
