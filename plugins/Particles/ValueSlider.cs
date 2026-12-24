using System.Numerics;
using Crucible.UI;

namespace Crucible.Particles.Editor;

/// <summary>
/// A number with its name, a slider, and a box to type it in (ADR 0185):
/// Speed and Wind. The box has it exactly; the slider goes in steps.
/// </summary>
internal sealed class ValueSlider : UIElement
{
    private const double Step = 0.1; // as a float it'd be 0.10000000149, and the box shows as many decimals

    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private bool _following; // the slider is being put where the value is

    public ValueSlider(string name, string toolTip, float most, float value)
    {
        Slider = new Slider { Minimum = 0, Maximum = most, Step = (float)Step, Value = value, Width = 80, ToolTip = toolTip, VerticalAlignment = VerticalAlignment.Center };
        Box = new NumberField { Minimum = 0, Maximum = most, Step = Step, Value = value, MinWidth = 0, Width = 44, ToolTip = toolTip, VerticalAlignment = VerticalAlignment.Center };
        Slider.ValueChanged += slider =>
        {
            if (!_following)
            {
                Box.Value = Math.Round((double)slider.Value, 1);
            }
        };
        Box.ValueChanged += box =>
        {
            _following = true;
            Slider.Value = (float)box.Value;
            _following = false;
            ValueChanged?.Invoke(this);
        };
        _row.Add(new Label(name) { ToolTip = toolTip, VerticalAlignment = VerticalAlignment.Center });
        _row.Add(Slider);
        _row.Add(Box);
        VerticalAlignment = VerticalAlignment.Center;
        AddChild(_row);
    }

    public Slider Slider { get; }

    public NumberField Box { get; }

    public event Action<ValueSlider>? ValueChanged;

    public float Value
    {
        get => (float)Box.Value;
        set
        {
            if (value != Value) // or it'd undo what's being typed
            {
                Box.Value = value;
            }
        }
    }
}

/// <summary>
/// Numbers that change too fast to read (ADR 0185): the highest in each half
/// second, until the next has passed.
/// </summary>
internal sealed class CostReading
{
    private const long Window = 500; // milliseconds

    private long _since;
    private uint _particles;
    private float _coverage;

    /// <summary>What to show.</summary>
    public EffectCost Shown { get; private set; }

    /// <summary>Each frame. The first shows at once.</summary>
    public void Add(EffectCost cost)
    {
        long now = Environment.TickCount64;
        _particles = Math.Max(_particles, cost.Particles);
        _coverage = MathF.Max(_coverage, cost.Coverage);
        if (_since != 0 && now - _since < Window)
        {
            return;
        }
        Shown = cost with { Particles = _particles, Coverage = _coverage };
        (_since, _particles, _coverage) = (now, 0, 0);
    }

    /// <summary>For another effect.</summary>
    public void Clear() => (_since, _particles, _coverage) = (0, 0, 0);
}
