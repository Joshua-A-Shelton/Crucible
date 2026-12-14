using System.Numerics;
using System.Text.Json;
using Crucible.Assets;

namespace Crucible.UI;

/// <summary>What kind of value a layout property holds: what the layout editor shows for it.</summary>
internal enum LayoutValueKind
{
    Number,
    Integer,
    Bool,
    Text,
    TextList,
    Enum,
    Color,
    Thickness,
    Vector2,
    Vector4,
    Asset,
    Anchors,
    GridLengths,
}

/// <summary>
/// One property a layout can set (ADR 0167): a styled property (any a theme
/// can set, by its name), or one of the table's own, for what styles don't
/// set: text, ranges, options, and an element's place in its parent.
/// </summary>
internal sealed class LayoutProperty(string name, Type owner, LayoutValueKind kind, Action<UIElement, JsonElement> apply)
{
    public string Name { get; } = name;

    /// <summary>The element type that has it (and its subclasses).</summary>
    public Type Owner { get; } = owner;

    public LayoutValueKind Kind { get; } = kind;

    /// <summary>An enum's names, for <see cref="LayoutValueKind.Enum"/>.</summary>
    public string[] Choices { get; init; } = [];

    /// <summary>The asset kind (an extension) of an <see cref="LayoutValueKind.Asset"/>.</summary>
    public string AssetKind { get; init; } = "";

    /// <summary>A place in the parent: shown with the parent's kind in mind.</summary>
    public bool IsPlacement { get; init; }

    /// <summary>Applies a value; throws InvalidDataException naming what it expected.</summary>
    public void Apply(UIElement element, JsonElement value) => apply(element, value);

    public bool AppliesTo(Type type) => Owner.IsAssignableFrom(type);
}

/// <summary>The layout table: the properties layouts set that aren't styled properties.</summary>
internal static class LayoutProperties
{
    private static readonly Dictionary<string, List<LayoutProperty>> _byName = new(StringComparer.Ordinal);

    public static IReadOnlyList<LayoutProperty> All { get; } = Build();

    /// <summary>The table's property of that name an element of <paramref name="type"/> has, or null.</summary>
    public static LayoutProperty? Find(string name, Type type) =>
        _byName.TryGetValue(name, out List<LayoutProperty>? candidates)
            ? candidates.FirstOrDefault(property => property.AppliesTo(type))
            : null;

    private static IReadOnlyList<LayoutProperty> Build()
    {
        List<LayoutProperty> all =
        [
            // Every element.
            new("ToolTip", typeof(UIElement), LayoutValueKind.Text, (e, v) => e.ToolTip = Text(v)),
            new("IsFocusable", typeof(UIElement), LayoutValueKind.Bool, (e, v) => e.IsFocusable = Bool(v)),
            new("TabIndex", typeof(UIElement), LayoutValueKind.Integer, (e, v) => e.TabIndex = Int(v)),
            new("IsHitTestVisible", typeof(UIElement), LayoutValueKind.Bool, (e, v) => e.IsHitTestVisible = Bool(v)),
            // Its place in its parent.
            new("Anchors", typeof(UIElement), LayoutValueKind.Anchors, (e, v) => e.Anchors = ReadAnchors(v)) { IsPlacement = true },
            new("Row", typeof(UIElement), LayoutValueKind.Integer, (e, v) => Grid.SetRow(e, Int(v))) { IsPlacement = true },
            new("Column", typeof(UIElement), LayoutValueKind.Integer, (e, v) => Grid.SetColumn(e, Int(v))) { IsPlacement = true },
            new("RowSpan", typeof(UIElement), LayoutValueKind.Integer, (e, v) => Grid.SetRowSpan(e, Int(v))) { IsPlacement = true },
            new("ColumnSpan", typeof(UIElement), LayoutValueKind.Integer, (e, v) => Grid.SetColumnSpan(e, Int(v))) { IsPlacement = true },
            new("Dock", typeof(UIElement), LayoutValueKind.Enum, (e, v) => DockPanel.SetDock(e, StyleValues.ReadEnum<Dock>(v)))
            {
                IsPlacement = true, Choices = Enum.GetNames<Dock>(),
            },
            // Panels.
            new("Orientation", typeof(StackPanel), LayoutValueKind.Enum, (e, v) => ((StackPanel)e).Orientation = StyleValues.ReadEnum<Orientation>(v))
            {
                Choices = Enum.GetNames<Orientation>(),
            },
            new("Spacing", typeof(StackPanel), LayoutValueKind.Number, (e, v) => ((StackPanel)e).Spacing = StyleValues.ReadFloat(v)),
            new("Columns", typeof(Grid), LayoutValueKind.GridLengths, (e, v) => Lengths(((Grid)e).Columns, v)),
            new("Rows", typeof(Grid), LayoutValueKind.GridLengths, (e, v) => Lengths(((Grid)e).Rows, v)),
            new("ColumnSpacing", typeof(Grid), LayoutValueKind.Number, (e, v) => ((Grid)e).ColumnSpacing = StyleValues.ReadFloat(v)),
            new("RowSpacing", typeof(Grid), LayoutValueKind.Number, (e, v) => ((Grid)e).RowSpacing = StyleValues.ReadFloat(v)),
            // Text.
            new("Text", typeof(Label), LayoutValueKind.Text, (e, v) => ((Label)e).Text = Text(v)),
            new("Wrap", typeof(Label), LayoutValueKind.Bool, (e, v) => ((Label)e).Wrap = Bool(v)),
            new("Text", typeof(ButtonBase), LayoutValueKind.Text, (e, v) => ((ButtonBase)e).Text = Text(v)),
            new("IsOn", typeof(Toggle), LayoutValueKind.Bool, (e, v) => ((Toggle)e).IsOn = Bool(v)),
            new("Text", typeof(TextField), LayoutValueKind.Text, (e, v) => ((TextField)e).Text = Text(v)),
            new("Multiline", typeof(TextField), LayoutValueKind.Bool, (e, v) => ((TextField)e).Multiline = Bool(v)),
            new("IsReadOnly", typeof(TextField), LayoutValueKind.Bool, (e, v) => ((TextField)e).IsReadOnly = Bool(v)),
            // Ranges: the range first, so the value isn't clamped to the old one.
            new("Minimum", typeof(Slider), LayoutValueKind.Number, (e, v) => ((Slider)e).Minimum = StyleValues.ReadFloat(v)),
            new("Maximum", typeof(Slider), LayoutValueKind.Number, (e, v) => ((Slider)e).Maximum = StyleValues.ReadFloat(v)),
            new("Step", typeof(Slider), LayoutValueKind.Number, (e, v) => ((Slider)e).Step = StyleValues.ReadFloat(v)),
            new("Value", typeof(Slider), LayoutValueKind.Number, (e, v) => ((Slider)e).Value = StyleValues.ReadFloat(v)),
            new("Minimum", typeof(NumberField), LayoutValueKind.Number, (e, v) => ((NumberField)e).Minimum = Double(v)),
            new("Maximum", typeof(NumberField), LayoutValueKind.Number, (e, v) => ((NumberField)e).Maximum = Double(v)),
            new("Step", typeof(NumberField), LayoutValueKind.Number, (e, v) => ((NumberField)e).Step = Double(v)),
            new("Value", typeof(NumberField), LayoutValueKind.Number, (e, v) => ((NumberField)e).Value = Double(v)),
            // Choices: the options first, so the index is in range.
            new("Options", typeof(Spinner), LayoutValueKind.TextList, (e, v) => ((Spinner)e).Options = TextList(v)),
            new("SelectedIndex", typeof(Spinner), LayoutValueKind.Integer, (e, v) => ((Spinner)e).SelectedIndex = Int(v)),
            new("Wraps", typeof(Spinner), LayoutValueKind.Bool, (e, v) => ((Spinner)e).Wraps = Bool(v)),
            new("Options", typeof(ComboBox), LayoutValueKind.TextList, (e, v) => ((ComboBox)e).Options = TextList(v)),
            new("SelectedIndex", typeof(ComboBox), LayoutValueKind.Integer, (e, v) => ((ComboBox)e).SelectedIndex = Int(v)),
            new("EstimatedItemHeight", typeof(ListBox), LayoutValueKind.Number, (e, v) => ((ListBox)e).EstimatedItemHeight = StyleValues.ReadFloat(v)),
            // Images.
            new("Texture", typeof(Image), LayoutValueKind.Asset, (e, v) => ((Image)e).Texture = Render.RenderAssets.AcquireTexture(StyleValues.ReadAssetId(v)))
            {
                AssetKind = "Texture",
            },
            new("Stretch", typeof(Image), LayoutValueKind.Enum, (e, v) => ((Image)e).Stretch = StyleValues.ReadEnum<Stretch>(v))
            {
                Choices = Enum.GetNames<Stretch>(),
            },
            new("SliceInsets", typeof(Image), LayoutValueKind.Thickness, (e, v) => ((Image)e).SliceInsets = StyleValues.ReadThickness(v)),
            new("Pixelated", typeof(Image), LayoutValueKind.Bool, (e, v) => ((Image)e).Pixelated = Bool(v)),
        ];
        foreach (LayoutProperty property in all)
        {
            if (!_byName.TryGetValue(property.Name, out List<LayoutProperty>? named))
            {
                _byName[property.Name] = named = [];
            }
            named.Add(property);
        }
        return all;
    }

    /// <summary>
    /// What a property of an element of <paramref name="type"/> holds, for
    /// the layout editor: the table's, else a styled property's by its value
    /// type. Null if it has no property of that name.
    /// </summary>
    public static (LayoutValueKind Kind, string[] Choices, string AssetKind)? Describe(string name, Type type)
    {
        if (Find(name, type) is { } property)
        {
            return (property.Kind, property.Choices, property.AssetKind);
        }
        if (StyledProperty.Find(name) is not { } styled || !styled.AppliesTo(type))
        {
            return null;
        }
        Type value = styled.ValueType;
        return value == typeof(float) ? (LayoutValueKind.Number, [], "")
            : value == typeof(bool) ? (LayoutValueKind.Bool, [], "")
            : value == typeof(Thickness) ? (LayoutValueKind.Thickness, [], "")
            : value == typeof(Vector2) ? (LayoutValueKind.Vector2, [], "")
            : value == typeof(Vector4) ? (name == "CornerRadii" ? LayoutValueKind.Vector4 : LayoutValueKind.Color, [], "")
            : value == typeof(AssetId) ? (LayoutValueKind.Asset, [], name == "Font" ? "Font" : "")
            : value.IsEnum ? (LayoutValueKind.Enum, Enum.GetNames(value), "")
            : (LayoutValueKind.Text, [], "");
    }

    /// <summary>
    /// The properties an element of <paramref name="type"/> can have in a
    /// parent of <paramref name="parent"/> (null at the top), by name: its
    /// place in that parent, the table's, then the styled ones.
    /// </summary>
    public static IReadOnlyList<string> Available(Type type, Type? parent)
    {
        List<string> names = [];
        foreach (LayoutProperty property in All.Where(property => property.IsPlacement))
        {
            bool fits = property.Name switch
            {
                "Anchors" => parent is not null && typeof(AnchorPanel).IsAssignableFrom(parent),
                "Dock" => parent is not null && typeof(DockPanel).IsAssignableFrom(parent),
                _ => parent is not null && typeof(Grid).IsAssignableFrom(parent),
            };
            if (fits)
            {
                names.Add(property.Name);
            }
        }
        foreach (LayoutProperty property in All.Where(property => !property.IsPlacement && property.AppliesTo(type)))
        {
            if (!names.Contains(property.Name))
            {
                names.Add(property.Name);
            }
        }
        foreach (StyledProperty styled in StyledProperty.All.Where(styled => styled.AppliesTo(type)).OrderBy(styled => styled.Name, StringComparer.Ordinal))
        {
            if (!names.Contains(styled.Name))
            {
                names.Add(styled.Name);
            }
        }
        return names;
    }

    /// <summary>The order properties are applied in: the table's order (ranges before values), styled ones after.</summary>
    public static int Order(string name) =>
        _byName.TryGetValue(name, out List<LayoutProperty>? named) ? All.IndexOf(named[0]) : int.MaxValue;

    private static int IndexOf(this IReadOnlyList<LayoutProperty> list, LayoutProperty property)
    {
        for (int i = 0; i < list.Count; ++i)
        {
            if (list[i] == property)
            {
                return i;
            }
        }
        return -1;
    }

    private static string Text(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString()! : throw Expected("text");

    private static bool Bool(JsonElement value) =>
        value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : throw Expected("true or false");

    private static int Int(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) ? number : throw Expected("a whole number");

    private static double Double(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number ? value.GetDouble() : throw Expected("a number");

    private static string[] TextList(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            throw Expected("a list of text");
        }
        string[] items = new string[value.GetArrayLength()];
        int i = 0;
        foreach (JsonElement item in value.EnumerateArray())
        {
            items[i++] = Text(item);
        }
        return items;
    }

    /// <summary>
    /// A preset ("Fill", "Center", "TopLeft", …), or
    /// <c>{ "Min": [x, y], "Max": [x, y], "OffsetMin": [x, y], "OffsetMax": [x, y] }</c>
    /// (any left out are zero; Max is Min when left out, as a point's).
    /// </summary>
    internal static Anchors ReadAnchors(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String)
        {
            return Preset(value.GetString()!) ?? throw Expected($"one of {string.Join(", ", AnchorPresets)} or an object");
        }
        if (value.ValueKind != JsonValueKind.Object)
        {
            throw Expected($"one of {string.Join(", ", AnchorPresets)} or an object");
        }
        Vector2 Read(string name, Vector2 fallback) =>
            value.TryGetProperty(name, out JsonElement part) ? StyleValues.ReadVector2(part) : fallback;
        Vector2 min = Read("Min", Vector2.Zero);
        Vector2 offsetMin = Read("OffsetMin", Vector2.Zero);
        return new Anchors(min, Read("Max", min), offsetMin, Read("OffsetMax", offsetMin));
    }

    internal static readonly string[] AnchorPresets =
        ["Fill", "TopLeft", "Top", "TopRight", "Left", "Center", "Right", "BottomLeft", "Bottom", "BottomRight"];

    internal static Anchors? Preset(string name) => name switch
    {
        "Fill" => Anchors.Fill,
        "TopLeft" => Anchors.TopLeft,
        "Top" => Anchors.Top,
        "TopRight" => Anchors.TopRight,
        "Left" => Anchors.Left,
        "Center" => Anchors.Center,
        "Right" => Anchors.Right,
        "BottomLeft" => Anchors.BottomLeft,
        "Bottom" => Anchors.Bottom,
        "BottomRight" => Anchors.BottomRight,
        _ => null,
    };

    /// <summary>"Auto", a number of pixels, or "2*" (a star's weight; "*" is 1).</summary>
    private static void Lengths(List<GridLength> into, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            throw Expected("a list of \"Auto\", pixels, or \"*\" weights");
        }
        into.Clear();
        foreach (JsonElement item in value.EnumerateArray())
        {
            into.Add(ReadLength(item));
        }
    }

    internal static GridLength ReadLength(JsonElement item)
    {
        if (item.ValueKind == JsonValueKind.Number)
        {
            return GridLength.Pixels(item.GetSingle());
        }
        string text = item.ValueKind == JsonValueKind.String ? item.GetString()! : "";
        if (text == "Auto")
        {
            return GridLength.Auto;
        }
        if (text.EndsWith('*') && (text.Length == 1 || float.TryParse(text.AsSpan(0, text.Length - 1),
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)))
        {
            return GridLength.Star(text.Length == 1 ? 1 : float.Parse(text.AsSpan(0, text.Length - 1),
                System.Globalization.CultureInfo.InvariantCulture));
        }
        throw Expected("\"Auto\", a number of pixels, or a \"*\" weight such as \"2*\"");
    }

    private static InvalidDataException Expected(string what) => new($"expected {what}");
}
