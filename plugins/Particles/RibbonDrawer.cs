using Crucible.Editor;
using Crucible.Serialization;
using Crucible.UI;

namespace Crucible.Particles.Editor;

/// <summary>
/// A Ribbon's card (ADR 0185): its fields, then its curves from its entity to
/// its tail on one graph, over its colors.
/// </summary>
internal sealed class RibbonDrawer : Drawer<Ribbon>
{
    public override UIElement Build(DrawerContext<Ribbon> context)
    {
        StackPanel body = new() { Spacing = 4 };
        foreach (SerializedField field in Ribbon.SerializedFields)
        {
            if (field.Header is { } heading) // the first curve's
            {
                Label label = new(heading);
                label.Classes.Add("field-header");
                body.Add(label);
                break;
            }
            if (context.Default(field.Name) is { } editor)
            {
                body.Add(editor);
            }
        }
        body.Add(context.Curves((nameof(Ribbon.WidthOverLife), "Width"), (nameof(Ribbon.OpacityOverLife), "Opacity"), (nameof(Ribbon.ColorOverLife), "Color")));
        return body;
    }
}
