using System.Text.Json.Nodes;
using Crucible.Physics;
using Crucible.Editor;
using Crucible.Serialization;
using Crucible.UI;

namespace Crucible.Physics.Editor;

/// <summary>
/// The Collider's section (ADR 0087, 0126): its generated fields, with the
/// notice that its model has no collision of that kind right under where the
/// model is chosen, the model's fields marked while it shows.
/// </summary>
internal sealed class ColliderDrawer(EditorContext plugin) : Drawer<Collider>
{
    private readonly List<FieldEditor> _model = [];
    private ColliderNotice? _notice;

    public override UIElement Build(DrawerContext<Collider> context)
    {
        StackPanel fields = new() { Spacing = 3 };
        foreach (SerializedField field in Collider.SerializedFields)
        {
            if (context.Default(field.Name) is FieldEditor editor)
            {
                fields.Add(editor);
                if (field.Name is "Mesh" or "MeshIndex")
                {
                    _model.Add(editor);
                }
            }
            if (field.Name == "MeshIndex")
            {
                _notice = new ColliderNotice(plugin);
                fields.Add(_notice);
            }
        }
        return fields;
    }

    public override void Update(DrawerContext<Collider> context)
    {
        if (_notice is null)
        {
            return;
        }
        _notice.Update(JsonNode.Parse(Json.Serialize(context.Value)));
        bool missing = _notice.Visibility == Visibility.Visible;
        foreach (FieldEditor editor in _model)
        {
            editor.Warns = missing;
        }
    }
}
