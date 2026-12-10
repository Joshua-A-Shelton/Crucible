using System.Text.Json.Nodes;
using Crucible.Physics;
using Crucible.Editor;
using Crucible.Serialization;
using Crucible.UI;

namespace Crucible.Physics.Editor;

/// <summary>
/// A MeshCollider's or ConvexCollider's section (ADR 0087, 0126, 0157): its
/// generated fields, with the notice that its model has no collision of that
/// kind right under where the model is chosen, the model's fields marked
/// while it shows.
/// </summary>
internal sealed class ColliderDrawer<T>(EditorContext plugin, ShapeKind kind, IReadOnlyList<SerializedField> fields)
    : Drawer<T> where T : IJsonSerialized<T>
{
    private readonly List<FieldEditor> _model = [];
    private ColliderNotice? _notice;

    public override UIElement Build(DrawerContext<T> context)
    {
        StackPanel built = new() { Spacing = 3 };
        foreach (SerializedField field in fields)
        {
            if (context.Default(field.Name) is FieldEditor editor)
            {
                built.Add(editor);
                if (field.Name is "Mesh" or "MeshIndex")
                {
                    _model.Add(editor);
                }
            }
            if (field.Name == "MeshIndex")
            {
                _notice = new ColliderNotice(plugin);
                built.Add(_notice);
            }
        }
        return built;
    }

    public override void Update(DrawerContext<T> context)
    {
        if (_notice is null)
        {
            return;
        }
        _notice.Update(JsonNode.Parse(Json.Serialize(context.Value)), kind);
        bool missing = _notice.Visibility == Visibility.Visible;
        foreach (FieldEditor editor in _model)
        {
            editor.Warns = missing;
        }
    }
}
