using System.Numerics;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// A folding section of a component's card (ADR 0189): its name, clicked
/// anywhere on its row to open or close it, over what it holds. Closed at
/// first; gone while nothing in it shows. Closed, its name is marked (class
/// <c>overridden</c>) for a field in it that differs from the prefab's.
/// </summary>
internal sealed class InspectorSection : UIElement
{
    private readonly SectionRow _row;
    private readonly StackPanel _body = new() { Spacing = 4, Margin = new Thickness(12, 0, 0, 0), Visibility = Visibility.Collapsed };

    public InspectorSection(string name)
    {
        SectionName = name;
        _row = new SectionRow(name);
        _row.Clicked += _ => IsOpen = !IsOpen;
        StackPanel all = new() { Spacing = 4 };
        all.Add(_row);
        all.Add(_body);
        AddChild(all);
    }

    public string SectionName { get; }

    public UIElement Row => _row;

    /// <summary>Whether its name shows that something in it is changed.</summary>
    public bool IsMarked { get; private set; }

    public bool IsOpen
    {
        get => _body.Visibility == Visibility.Visible;
        set
        {
            _body.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            _row.Shows(value);
            Mark();
        }
    }

    public void Add(UIElement element) => _body.Add(element);

    /// <summary>Each frame, after what it holds: whether it shows, and its mark.</summary>
    public void Update()
    {
        Visibility = _body.Children.Any(child => child.Visibility == Visibility.Visible && !child.Classes.Contains("field-header"))
            ? Visibility.Visible
            : Visibility.Collapsed;
        Mark();
    }

    private void Mark()
    {
        bool marked = !IsOpen && _body.Children.Any(HoldsChange);
        if (marked != IsMarked)
        {
            IsMarked = marked;
            _row.Marks(marked);
            InvalidateVisual();
        }
    }

    private static bool HoldsChange(UIElement element) => element switch
    {
        FieldEditor field => field.IsOverridden,
        CurveField curves => curves.IsOverridden,
        _ => element.Children.Any(HoldsChange),
    };

    // As a changed field's bar.
    protected override void OnDraw(Canvas canvas)
    {
        if (IsMarked)
        {
            canvas.FillRect(new Vector2(-6, 0), new Vector2(2, _row.ActualSize.Y), Shell.ThemeColor("override"), 1);
        }
    }
}

/// <summary>A section's row: its arrow and its name, one button.</summary>
internal sealed class SectionRow : ButtonBase
{
    private readonly Icon _arrow = EditorIcons.Icon("chevron-right");
    private readonly Label _name;

    public SectionRow(string name)
    {
        _arrow.Classes.Add("small");
        _arrow.VerticalAlignment = VerticalAlignment.Center;
        _name = new Label(name) { VerticalAlignment = VerticalAlignment.Center };
        _name.Classes.Add("section-name");
        StackPanel row = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
        row.Add(_arrow);
        row.Add(_name);
        Content = row;
    }

    public void Shows(bool open) => _arrow.Glyph = EditorIcons.Glyph(open ? "chevron-down" : "chevron-right");

    public void Marks(bool changed) => _name.Classes.Set("overridden", changed);
}
