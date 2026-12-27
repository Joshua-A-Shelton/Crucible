using System.Drawing;
using System.Numerics;

namespace Crucible.UI;

/// <summary>A progress bar's filled part, from its left to its value.</summary>
public sealed class ProgressFill : UIElement
{
    internal ProgressFill()
    {
    }
}

/// <summary>
/// How far something has got (ADR 0194): filled from the left by
/// <see cref="Value"/>, 0 to 1. It shows and takes no input; a
/// <see cref="Slider"/> is one the player moves. Its background is the empty
/// part, and <c>ProgressFill</c> styles the filled one.
/// </summary>
public class ProgressBar : UIElement
{
    private readonly ProgressFill _fill = new();
    private float _value;

    public ProgressBar() => AddChild(_fill);

    /// <summary>0 (empty) to 1 (full), clamped.</summary>
    public float Value
    {
        get => _value;
        set
        {
            float clamped = float.IsNaN(value) ? 0 : Math.Clamp(value, 0, 1);
            if (clamped != _value)
            {
                _value = clamped;
                InvalidateArrange();
            }
        }
    }

    public ProgressFill Fill => _fill;

    protected override Vector2 MeasureCore(Vector2 available)
    {
        _fill.Measure(available);
        return _fill.DesiredSize;
    }

    protected override void ArrangeCore(RectangleF content) =>
        _fill.Arrange(content with { Width = content.Width * _value });
}
