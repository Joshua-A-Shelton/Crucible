using System.Numerics;
using System.Text.Json.Nodes;
using Crucible.Animation;
using Crucible.Serialization;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// The Inspector's editor for a component's <see cref="SmallCurve"/> and
/// <see cref="SmallColorRamp"/> fields (ADR 0185): the curves on one graph, a
/// strip under it for each ramp. One alone is under its own name, so it isn't
/// said again. A point past the most one holds isn't added.
/// </summary>
internal sealed class CurveField : UIElement
{
    private const float GraphHeight = 190, GraphHeightAlone = 150;

    // sRGB, the effect tab's: told apart by colorblind eyes too, in this order.
    private static readonly Vector4[] _colors =
    [
        new(0.200f, 0.549f, 0.929f, 1), new(0.824f, 0.557f, 0.020f, 1), new(0.922f, 0.384f, 0.388f, 1), new(0, 0.659f, 0.533f, 1),
    ];

    // The effect tab's Material Data (ADR 0189): violet there, and rising again once it's emptied.
    private const string MaterialData = "Material Data";
    private static readonly Vector4 _materialDataColor = new(0.941f, 0.651f, 1, 1);
    private static readonly SmallCurve _rising = new(new(0, 0), new(1, 1));

    private static readonly DrawerCodec<SmallCurve> _curves = DrawerCodecs.For<SmallCurve>();
    private static readonly DrawerCodec<SmallColorRamp> _ramps = DrawerCodecs.For<SmallColorRamp>();

    private sealed class Part(SerializedField field)
    {
        public SerializedField Field { get; } = field;
        public CurveLine? Line;
        public int Index; // the line's in the graph
        public ColorRampEditor? Ramp;
        public Label? Name;
        public string Shown = "";
        public bool Overridden;
    }

    private readonly Part[] _parts;
    private readonly CurveGraph? _graph;
    private bool _dragged;

    public CurveField((SerializedField Field, string Name)[] fields, bool named)
    {
        StackPanel all = new() { Spacing = 4 };
        _parts = [.. fields.Select(each => new Part(each.Field))];
        for (int i = 0; i < fields.Length; ++i)
        {
            Part part = _parts[i];
            if (IsRamp(part.Field))
            {
                continue;
            }
            if (_graph is null)
            {
                _graph = new CurveGraph { Height = named ? GraphHeight : GraphHeightAlone, ShowsNames = named };
                _graph.CurveChanged += CurveChanged;
                all.Add(_graph);
            }
            bool limited = !float.IsNaN(part.Field.Min);
            part.Index = _graph.Lines.Count;
            part.Line = new CurveLine(fields[i].Name,
                fields[i].Name == MaterialData ? _materialDataColor : _colors[part.Index % _colors.Length],
                limited ? part.Field.Min : float.MinValue, limited ? part.Field.Max : float.MaxValue);
            _graph.Add(part.Line);
            (Button button, part.Name) = _graph.NameOf(part.Index);
            Watch(button, part);
        }
        for (int i = 0; i < fields.Length; ++i)
        {
            Part part = _parts[i];
            if (IsRamp(part.Field))
            {
                part.Ramp = new ColorRampEditor { ShowsName = named };
                part.Name = part.Ramp.NameLabel;
                part.Name.Text = fields[i].Name;
                part.Ramp.RampChanged += ramp => RampChanged(part, ramp);
                Watch(part.Name, part);
                all.Add(part.Ramp);
            }
        }
        AddChild(all);
    }

    /// <summary>A field's new value, as JSON.</summary>
    public event Action<SerializedField, JsonNode?>? Changed;

    /// <summary>What was dragged isn't any more, or this is gone.</summary>
    public event Action? LetGo;

    /// <summary>A field's name, right-clicked.</summary>
    public event Action<SerializedField, UIElement, PointerEvent>? NamePressed;

    /// <summary>Whether a point is being dragged: its changes are one edit until it's let go.</summary>
    public bool IsDragging => _graph?.IsDragging == true || _parts.Any(part => part.Ramp?.IsDragging == true);

    /// <summary>Whether any of its fields differs from its prefab's.</summary>
    public bool IsOverridden => _parts.Any(part => part.Overridden);

    public static bool IsCurve(SerializedField field) =>
        field.Kind == FieldKind.Serialized && ReferenceEquals(field.Fields, SmallCurve.SerializedFields);

    public static bool IsRamp(SerializedField field) =>
        field.Kind == FieldKind.Serialized && ReferenceEquals(field.Fields, SmallColorRamp.SerializedFields);

    public static bool Holds(SerializedField field) => IsCurve(field) || IsRamp(field);

    /// <summary>Each frame: a field as it is now, and whether it differs from its prefab's.</summary>
    public void Show(int index, JsonNode? value, bool overridden)
    {
        if (_dragged && !IsDragging)
        {
            _dragged = false;
            LetGo?.Invoke();
        }
        // The graph itself is as tall when its names need another row.
        if (_graph is { ShowsNames: true } && _graph.Height != GraphHeight + _graph.WrappedHeight)
        {
            _graph.Height = GraphHeight + _graph.WrappedHeight;
        }
        Part part = _parts[index];
        part.Name!.Classes.Set("overridden", overridden);
        part.Overridden = overridden;
        string text = value?.ToJsonString() ?? "";
        if (text != part.Shown)
        {
            part.Shown = text;
            Set(part, value);
        }
    }

    private void Set(Part part, JsonNode? value)
    {
        if (part.Line is not null)
        {
            part.Line.Curve = _curves.Read(value);
            _graph!.Refresh();
        }
        else
        {
            part.Ramp!.Ramp = _ramps.Read(value);
        }
    }

    private void Watch(UIElement name, Part part) => name.PointerDown += (_, e) =>
    {
        if (e.Button == PointerButton.Right)
        {
            NamePressed?.Invoke(part.Field, name, e);
        }
    };

    private void CurveChanged(CurveLine line)
    {
        Part part = _parts.First(each => each.Line == line);
        if (line.Curve.Points.Length > SmallCurve.MostPoints)
        {
            // One too many: as it was, with nothing chosen for the press to drag.
            Set(part, Before(part));
            _graph!.Select(part.Index);
            return;
        }
        if (line.Name == MaterialData && line.Curve.Points.IsEmpty)
        {
            JsonNode? rising = _curves.Write(_rising);
            Set(part, rising);
            _graph!.Select(part.Index);
            Change(part, rising);
            return;
        }
        Change(part, _curves.Write((SmallCurve)line.Curve));
    }

    private void RampChanged(Part part, ColorRampEditor ramp)
    {
        if (ramp.Ramp.Stops.Length > SmallColorRamp.MostStops)
        {
            Set(part, Before(part));
            ramp.Select(-1);
            return;
        }
        Change(part, _ramps.Write((SmallColorRamp)ramp.Ramp));
    }

    private static JsonNode? Before(Part part) => part.Shown.Length > 0 ? JsonNode.Parse(part.Shown) : null;

    private void Change(Part part, JsonNode? value)
    {
        part.Shown = value?.ToJsonString() ?? "";
        _dragged |= IsDragging;
        Changed?.Invoke(part.Field, value);
    }

    // The card can go while a point is held.
    protected override void OnDetached(UIRoot root)
    {
        _dragged = false;
        LetGo?.Invoke();
    }
}
