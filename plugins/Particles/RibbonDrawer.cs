using Crucible.Ecs;
using Crucible.Editor;
using Crucible.Render2D;
using Crucible.Serialization;
using Crucible.UI;

namespace Crucible.Particles.Editor;

/// <summary>
/// A Ribbon's card (ADRs 0185, 0189): what's changed most, then folding
/// sections, its curves from its entity to its tail on one graph in the first.
/// </summary>
internal sealed class RibbonDrawer : Drawer<Ribbon>
{
    private UIElement? _length;

    public override UIElement Build(DrawerContext<Ribbon> context) => Fields(Ribbon.SerializedFields,
        name => name switch
        {
            nameof(Ribbon.TextureLength) => _length = context.Default(name),
            _ when OnGraph(name) => null,
            _ => context.Default(name),
        },
        (name, content) => context.Section(name, content),
        context.Curves((nameof(Ribbon.WidthOverLife), "Width"), (nameof(Ribbon.OpacityOverLife), "Opacity"), (nameof(Ribbon.ColorOverLife), "Color")));

    public override void Update(DrawerContext<Ribbon> context) => Show(_length, context.Value.Material != default);

    internal static bool OnGraph(string field) => field.EndsWith("OverLife", StringComparison.Ordinal);

    // Its fields as their hints section them, the curves together where the first is.
    internal static StackPanel Fields(IReadOnlyList<SerializedField> fields, Func<string, UIElement?> editorOf,
        Func<string, UIElement?[], UIElement>? sectionOf = null, UIElement? curves = null)
    {
        StackPanel body = new() { Spacing = 4 };
        string? section = null;
        List<UIElement?> held = [];
        foreach (SerializedField field in fields)
        {
            if (field.Section is { } next)
            {
                End();
                section = next;
            }
            UIElement? editor = editorOf(field.Name);
            if (OnGraph(field.Name))
            {
                (editor, curves) = (curves, null);
            }
            if (section is not null)
            {
                held.Add(editor);
            }
            else if (editor is not null)
            {
                body.Add(editor);
            }
        }
        End();
        return body;

        void End()
        {
            if (section is not null)
            {
                body.Add(sectionOf!(section, [.. held]));
                held.Clear();
            }
        }
    }

    internal static void Show(UIElement? field, bool shown)
    {
        if (field is not null)
        {
            field.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}

/// <summary>A Ribbon2D's card (ADR 0189), as a Ribbon's, with its material's data on the graph.</summary>
internal sealed class Ribbon2DDrawer : Drawer<Ribbon2D>
{
    private UIElement? _layer, _length;

    // The Sorting Layer field shows only while it counts: unticked, or with no sprite to take one from.
    internal static void ShowLayer(UIElement? field, EditorContext editor, Entity entity, bool usesSprite)
    {
        bool shown = true;
        if (usesSprite && editor.Scene.World is { } world)
        {
            for (Entity at = entity; shown && !at.IsNull && world.IsAlive(at); at = world.ParentOf(at))
            {
                shown = !world.Has(at, Components.Of<Sprite>());
            }
        }
        RibbonDrawer.Show(field, shown);
    }

    public override void Update(DrawerContext<Ribbon2D> context)
    {
        ShowLayer(_layer, context.Editor, context.Entity, context.Value.UseSpriteLayer);
        // It repeats a picture: a texture's, or a material's own.
        RibbonDrawer.Show(_length, context.Value.Texture != default || context.Value.Material != default);
    }

    public override UIElement Build(DrawerContext<Ribbon2D> context) => RibbonDrawer.Fields(Ribbon2D.SerializedFields,
        name => name switch
        {
            nameof(Ribbon2D.SortingLayer) => _layer = context.Default(name),
            nameof(Ribbon2D.TextureLength) => _length = context.Default(name),
            _ when RibbonDrawer.OnGraph(name) => null,
            _ => context.Default(name),
        },
        (name, content) => context.Section(name, content),
        context.Curves((nameof(Ribbon2D.WidthOverLife), "Width"), (nameof(Ribbon2D.OpacityOverLife), "Opacity"),
            (nameof(Ribbon2D.MaterialDataOverLife), "Material Data"), (nameof(Ribbon2D.ColorOverLife), "Color")));
}

/// <summary>A ParticleEffect2D's card (ADR 0189): its fields, Sorting Layer among them while it counts.</summary>
internal sealed class ParticleEffect2DDrawer : Drawer<ParticleEffect2D>
{
    private UIElement? _layer;

    public override UIElement Build(DrawerContext<ParticleEffect2D> context) =>
        RibbonDrawer.Fields(ParticleEffect2D.SerializedFields,
            name => name == nameof(ParticleEffect2D.SortingLayer) ? _layer = context.Default(name) : context.Default(name));

    public override void Update(DrawerContext<ParticleEffect2D> context) =>
        Ribbon2DDrawer.ShowLayer(_layer, context.Editor, context.Entity, context.Value.UseSpriteLayer);
}
