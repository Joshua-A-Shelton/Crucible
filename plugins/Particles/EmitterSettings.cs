using System.Numerics;
using Crucible.Assets;
using Crucible.Editor;
using Crucible.Serialization;
using Crucible.UI;

namespace Crucible.Particles.Editor;

/// <summary>
/// One emitter's settings as fields (ADR 0185), beside an effect's preview:
/// each edit one undo step, a number scrubbed or a color picked too.
/// Settings that change nothing as things are aren't shown.
/// </summary>
internal sealed class EmitterSettings : UIElement
{
    private readonly ParticleEffectWorkspace _tab;
    private readonly StackPanel _all = new() { Spacing = 6, Margin = new Thickness(8, 8, 14, 8) };
    private readonly StackPanel _bursts = new() { Spacing = 4 };
    private readonly List<Action<EmitterData>> _show = [];
    private readonly List<Func<bool>> _held = [];
    private EmitterData? _shown;
    private bool _showing;

    private readonly bool _is2D;

    public EmitterSettings(ParticleEffectWorkspace tab)
    {
        (_tab, _is2D) = (tab, tab.Is2D);
        Build();
        AddChild(_all); // the Inspector scrolls it
    }

    /// <summary>The fields by their names, as "Lifetime" or "Lifetime To" (the checks).</summary>
    internal Dictionary<string, UIElement> Fields { get; } = [];

    /// <summary>A number is being scrubbed, or a color picked.</summary>
    public bool IsHeld => _held.Exists(held => held());

    /// <summary>An emitter's settings, or none.</summary>
    public void Show(EmitterData? emitter)
    {
        _shown = emitter;
        _all.Visibility = emitter is null ? Visibility.Collapsed : Visibility.Visible;
        if (emitter is null)
        {
            return;
        }
        _showing = true;
        foreach (Action<EmitterData> show in _show)
        {
            show(emitter);
        }
        _showing = false;
    }

    private void Build()
    {
        Heading("Emission");
        Number("Rate", "Particles a second, one after another", 0, ParticlesImporter.MostParticles, 1, one => one.Rate, (one, v) => one.Rate = v);
        BuildBursts();
        Flag("Looping", "Over and over, rather than once", one => one.Looping, (one, v) => one.Looping = v);
        Number("Duration", "Seconds it makes particles for; looping, how long a loop is", 0, 3600, 0.1, one => one.Duration, (one, v) => one.Duration = v);
        Number("Delay", "Seconds before it begins", 0, 3600, 0.1, one => one.Delay, (one, v) => one.Delay = v);
        Number("Max Particles", "The most alive at once; more aren't made until some die", 1, ParticlesImporter.MostParticles, 1,
            one => one.MaxParticles, (one, v) => one.MaxParticles = (int)MathF.Round(v));
        Choice("Space", "World: left behind where they were made. Local: carried along with the effect",
            one => one.Space, (one, v) => one.Space = v);

        Heading("Shape");
        const string shapeTip = "Where particles start, and which way they go";
        if (_is2D)
        {
            Choice("Shape", shapeTip, one => one.Shape2D, (one, v) => one.Shape2D = v);
            When(Number("Radius", "Meters", 0, 1000, 0.05, one => one.Radius, (one, v) => one.Radius = v),
                one => one.Shape2D is EmitterShape2D.Circle or EmitterShape2D.Fan);
            When(Number("Angle", "Degrees: how far a fan opens to each side", -90, 180, 1, one => one.Angle, (one, v) => one.Angle = v),
                one => one.Shape2D is EmitterShape2D.Fan);
            When(Vector("Rectangle Size", "Meters", 2, one => one.BoxSize, (one, v) => one.BoxSize = v), one => one.Shape2D is EmitterShape2D.Rectangle);
            When(Flag("Edge Only", "From its edge, rather than all through it", one => one.SurfaceOnly, (one, v) => one.SurfaceOnly = v),
                one => one.Shape2D is EmitterShape2D.Circle or EmitterShape2D.Rectangle);
        }
        else
        {
            BuildShape3D(shapeTip);
        }
        BuildRest();
    }

    private void BuildShape3D(string tip)
    {
        Choice("Shape", tip, one => one.Shape, (one, v) => one.Shape = v);
        When(Number("Radius", "Meters", 0, 1000, 0.05, one => one.Radius, (one, v) => one.Radius = v),
            one => one.Shape is EmitterShape.Sphere or EmitterShape.Cone or EmitterShape.Ring);
        When(Number("Angle", "Degrees: how far a cone opens, or a ring is raised", -90, 180, 1, one => one.Angle, (one, v) => one.Angle = v),
            one => one.Shape is EmitterShape.Cone or EmitterShape.Ring);
        When(Vector("Box Size", "Meters", 3, one => one.BoxSize, (one, v) => one.BoxSize = v), one => one.Shape is EmitterShape.Box);
        When(Flag("Surface Only", "From its surface, or a cone's rim, rather than all through it", one => one.SurfaceOnly, (one, v) => one.SurfaceOnly = v),
            one => one.Shape is EmitterShape.Sphere or EmitterShape.Cone or EmitterShape.Box);
    }

    private void BuildRest()
    {
        Heading("Start");
        Range("Lifetime", "Seconds", 0.01f, 3600, 0.1, one => one.Lifetime, (one, v) => one.Lifetime = v);
        Range("Speed", "Meters a second; below 0, the other way", -1000, 1000, 0.1, one => one.Speed, (one, v) => one.Speed = v);
        Range("Size", _is2D ? "Times the picture's own size; 1 is as a sprite shows it" : "Meters", 0, 1000, _is2D ? 0.1 : 0.01, one => one.Size, (one, v) => one.Size = v);
        Range("Turn", "Degrees, clockwise", -36000, 36000, 1, one => one.Turn, (one, v) => one.Turn = v);
        Range("Spin", "Degrees a second", -36000, 36000, 1, one => one.Spin, (one, v) => one.Spin = v);
        ColorField first = ColorOf("Color", one => one.ColorA, (one, v) =>
        {
            // One color until the second says otherwise.
            one.ColorB = one.ColorB == one.ColorA ? v : one.ColorB;
            one.ColorA = v;
        });
        ColorField second = ColorOf("Color To", one => one.ColorB, (one, v) => one.ColorB = v);
        Value("Color", "Each particle's own, between the two", Pair(first, second));

        Heading("Forces");
        Number("Gravity", "1 falls as things do; below 0 rises", -100, 100, 0.05, one => one.Gravity, (one, v) => one.Gravity = v);
        Number("Drag", "How much of its speed it loses, a second", 0, 1000, 0.05, one => one.Drag, (one, v) => one.Drag = v);
        Number("Wind", "How much of the Wind it moves with", -10, 10, 0.05, one => one.Wind, (one, v) => one.Wind = v);
        Number("Turbulence", "How hard it's stirred, in meters a second", 0, 1000, 0.05, one => one.Turbulence, (one, v) => one.Turbulence = v);
        When(Number("Eddy Size", "Meters from one eddy to the next", 0.01f, 10000, 0.1, one => one.TurbulenceSize, (one, v) => one.TurbulenceSize = v),
            one => one.Turbulence > 0);

        Heading("Look");
        if (_is2D)
        {
            AssetOf("Texture", "The picture each particle shows; none is a white square", "Change Texture", ".crtexture", one => one.Texture, (one, v) => one.Texture = v);
            AssetOf("Material", "What a particle is drawn with: a sprite material, or none for plain sprites", "Change Material", ".crmat", one => one.Material, (one, v) => one.Material = v, MaterialUse.Sprite);
            Choice("Facing", "Camera: as the picture is. Along: turned to the way it moves", one => one.Facing2D, (one, v) => one.Facing2D = v);
        }
        else
        {
            AssetOf("Material", "What a particle is drawn with: one that blends, as ParticleUnlit or ParticleToon", "Change Material", ".crmat", one => one.Material, (one, v) => one.Material = v, MaterialUse.Particle);
            Choice("Facing", "Camera: always toward it. Along: the way it moves. Flat: up, like a ring on the ground", one => one.Facing, (one, v) => one.Facing = v);
        }
        When(Number("Stretch", "Seconds of its movement added to its length", 0, 100, 0.01, one => one.Stretch, (one, v) => one.Stretch = v),
            one => _is2D ? one.Facing2D == EmitterFacing2D.Along : one.Facing == EmitterFacing.Along);
        if (_is2D)
        {
            Choice("In Front", "Which of its particles cover the others: the newest or the oldest", one => one.InFront, (one, v) => one.InFront = v);
            Flag("Unlit", "Left as drawn by 2D lights", one => one.Unlit, (one, v) => one.Unlit = v);
        }
        else
        {
            Flag("Sorted", "Farthest first, so see-through ones cover each other right; not needed for ones that add light", one => one.Sorted, (one, v) => one.Sorted = v);
        }
        Number("Columns", _is2D ? "The flipbook's frames across, in its texture" : "The flipbook's frames across, in the material's texture", 1, 256, 1, one => one.Columns, (one, v) => one.Columns = (int)MathF.Round(v));
        Number("Rows", "The flipbook's frames down", 1, 256, 1, one => one.Rows, (one, v) => one.Rows = (int)MathF.Round(v));
        When(Number("Frame Rate", "Frames a second; 0 plays them once over each particle's life", 0, 1000, 1, one => one.FrameRate, (one, v) => one.FrameRate = v),
            one => one.Columns * one.Rows > 1);
        When(Flag("Random Frame", "Each particle starts on a frame of its own", one => one.RandomFrame, (one, v) => one.RandomFrame = v),
            one => one.Columns * one.Rows > 1);
    }

    private void Edit(string key, Action<EmitterData> change, string? title = null, bool held = false)
    {
        if (!_showing)
        {
            _tab.EditSelected(title ?? $"Change {key}", key, change, held);
        }
    }

    // -----------------------------------------------------------------------
    // Fields
    // -----------------------------------------------------------------------

    private void Heading(string text)
    {
        Label heading = new(text) { FontSize = 12 };
        heading.Classes.Add("field-name"); // muted
        StackPanel group = new() { Spacing = 2, Margin = new Thickness(0, 6, 0, 0) };
        group.Add(heading);
        group.Add(new UIElement { Height = 1, Background = _tab.Editor.Theme.Color("divider") });
        _all.Add(group);
    }

    private UIElement Value(string label, string tip, UIElement field)
    {
        field.ToolTip = tip;
        Fields.TryAdd(label, field);
        Label name = new(label) { Width = 88, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center };
        DockPanel row = new();
        DockPanel.SetDock(name, Dock.Left);
        row.Add(name);
        row.Add(field);
        _all.Add(row);
        return row;
    }

    // A row shown only while its setting does something.
    private void When(UIElement row, Func<EmitterData, bool> matters) =>
        _show.Add(one => row.Visibility = matters(one) ? Visibility.Visible : Visibility.Collapsed);

    private NumberField NumberOf(string key, string title, double least, double most, double step, Func<EmitterData, float> get,
        Action<EmitterData, float> set)
    {
        NumberField field = new() { Minimum = least, Maximum = most, Step = step, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
        bool Held() => (field.State & UIState.Pressed) != 0;
        field.ValueChanged += f => Edit(key, one => set(one, (float)f.Value), title, Held());
        _held.Add(Held);
        _show.Add(one =>
        {
            // As the file has it: 0.7, not a float's 0.699999988.
            double value = double.Parse(get(one).ToString("R", System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture);
            if (field.Value != value)
            {
                field.Value = value;
            }
        });
        return field;
    }

    private UIElement Number(string label, string tip, double least, double most, double step, Func<EmitterData, float> get, Action<EmitterData, float> set) =>
        Value(label, tip, NumberOf(label, $"Change {label}", least, most, step, get, set));

    // A value while the two are the same; changing the second makes a range.
    private void Range(string label, string tip, double least, double most, double step, Func<EmitterData, ValueRange> get, Action<EmitterData, ValueRange> set)
    {
        string title = $"Change {label}";
        NumberField from = NumberOf(label, title, least, most, step, one => get(one).From, (one, v) =>
        {
            ValueRange range = get(one);
            set(one, range.From == range.To ? v : new ValueRange(v, MathF.Max(v, range.To)));
        });
        NumberField to = NumberOf(label + " To", title, least, most, step, one => get(one).To,
            (one, v) => set(one, new ValueRange(MathF.Min(get(one).From, v), v)));
        to.ToolTip = $"{tip}. The most: higher than the first, each particle has its own between them";
        Fields[label] = from;
        Fields[label + " To"] = to;
        UIElement both = Pair(from, to);
        Value(label, "", both);
        from.ToolTip = tip;
    }

    private static Grid Pair(UIElement first, UIElement second)
    {
        Grid both = new() { ColumnSpacing = 4 };
        both.Columns.Add(GridLength.Star());
        both.Columns.Add(GridLength.Star());
        Grid.SetColumn(second, 1);
        both.Add(first);
        both.Add(second);
        return both;
    }

    private UIElement Vector(string label, string tip, int axes, Func<EmitterData, Vector3> get, Action<EmitterData, Vector3> set)
    {
        Grid all = new() { ColumnSpacing = 4 };
        for (int i = 0; i < axes; ++i)
        {
            int axis = i;
            NumberField field = NumberOf(label, $"Change {label}", 0, 1000, 0.05, one => get(one)[axis], (one, v) =>
            {
                Vector3 changed = get(one);
                changed[axis] = v;
                set(one, changed);
            });
            field.ToolTip = $"{"XYZ"[axis]}, in meters";
            all.Columns.Add(GridLength.Star());
            Grid.SetColumn(field, axis);
            all.Add(field);
            Fields[$"{label} {"XYZ"[axis]}"] = field;
        }
        return Value(label, tip, all);
    }

    private UIElement Flag(string label, string tip, Func<EmitterData, bool> get, Action<EmitterData, bool> set)
    {
        Toggle toggle = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Start };
        toggle.Changed += t => Edit("", one => set(one, t.IsOn), $"Change {label}");
        _show.Add(one => toggle.IsOn = get(one));
        return Value(label, tip, toggle);
    }

    private void Choice<T>(string label, string tip, Func<EmitterData, T> get, Action<EmitterData, T> set) where T : struct, Enum
    {
        T[] values = Enum.GetValues<T>();
        ComboBox box = new() { MinWidth = 0, Options = [.. values.Select(value => value.ToString())], VerticalAlignment = VerticalAlignment.Center };
        box.SelectionChanged += b =>
        {
            if (b.SelectedIndex >= 0)
            {
                Edit("", one => set(one, values[b.SelectedIndex]), $"Change {label}");
            }
        };
        _show.Add(one => box.SelectedIndex = Array.IndexOf(values, get(one)));
        Value(label, tip, box);
    }

    // The file's colors are sRGB, a ColorField's linear.
    private ColorField ColorOf(string label, Func<EmitterData, Vector3> get, Action<EmitterData, Vector3> set)
    {
        ColorField field = new() { HasAlpha = false, VerticalAlignment = VerticalAlignment.Center };
        field.ColorChanged += f => Edit(label, one => set(one,
                new Vector3(Srgb(f.Color.X), Srgb(f.Color.Y), Srgb(f.Color.Z))), "Change Color", field.Picker.IsOpen);
        _held.Add(() => field.Picker.IsOpen);
        _show.Add(one =>
        {
            Vector3 color = get(one);
            if (!field.Picker.IsOpen)
            {
                field.Color = new Vector4(ColorPicker.ToLinear(color.X), ColorPicker.ToLinear(color.Y), ColorPicker.ToLinear(color.Z), 1);
            }
        });
        Fields[label] = field;
        return field;
    }

    private static float Srgb(float linear) => MathF.Round(Math.Clamp(ColorPicker.ToSrgb(linear), 0, 1), 3);

    // -----------------------------------------------------------------------
    // Bursts, and the material and texture
    // -----------------------------------------------------------------------

    private void BuildBursts()
    {
        Button add = new("+ Burst") { HorizontalAlignment = HorizontalAlignment.Start, ToolTip = "Particles made all at once, so many seconds in" };
        add.Clicked += _ => Edit("", one => one.Bursts = [.. one.Bursts, new EmitterBurstData(0, 20)], "Add Burst");
        Fields["Add Burst"] = add;
        StackPanel all = new() { Spacing = 4 };
        all.Add(_bursts);
        all.Add(add);
        Value("Bursts", "", all);
        List<Action<EmitterData>> rows = [];
        _show.Add(one =>
        {
            if (rows.Count != one.Bursts.Count)
            {
                _bursts.Clear();
                rows.Clear();
                for (int i = 0; i < one.Bursts.Count; ++i)
                {
                    rows.Add(BurstRow(i));
                }
            }
            foreach (Action<EmitterData> row in rows)
            {
                row(one);
            }
        });
    }

    private Action<EmitterData> BurstRow(int index)
    {
        NumberField time = new() { Minimum = 0, Maximum = 3600, Step = 0.1, MinWidth = 0, ToolTip = "Seconds in, of each loop", VerticalAlignment = VerticalAlignment.Center };
        NumberField count = new() { Minimum = 1, Maximum = ParticlesImporter.MostParticles, Step = 1, MinWidth = 0, ToolTip = "How many", VerticalAlignment = VerticalAlignment.Center };
        void Change(NumberField field) => Edit($"Burst {index}", one =>
        {
            EmitterBurstData[] bursts = [.. one.Bursts];
            bursts[index] = new EmitterBurstData((float)time.Value, (int)Math.Round(count.Value));
            one.Bursts = bursts;
        }, "Change Burst", (field.State & UIState.Pressed) != 0);
        time.ValueChanged += Change;
        count.ValueChanged += Change;
        Button remove = EditorIcons.Button("x", "Remove");
        remove.Clicked += _ => Edit("", one => one.Bursts = [.. one.Bursts.Where((_, i) => i != index)], "Remove Burst");
        DockPanel row = new();
        DockPanel.SetDock(remove, Dock.Right);
        row.Add(remove);
        row.Add(Pair(time, count));
        _bursts.Add(row);
        Fields[$"Burst {index + 1} Time"] = time;
        Fields[$"Burst {index + 1} Count"] = count;
        return one =>
        {
            time.Value = Math.Round(one.Bursts[index].Time, 4);
            count.Value = one.Bursts[index].Count;
        };
    }

    // An asset of a kind, by its name; "None" is there to choose where it's allowed.
    private void AssetOf(string label, string tip, string title, string kind, Func<EmitterData, AssetId> get, Action<EmitterData, AssetId> set,
        MaterialUse? use = null)
    {
        ComboBox box = new() { MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
        List<AssetId> ids = [];
        void List(AssetId held)
        {
            AssetDatabase? database = _tab.Editor.Assets.Database;
            List<(string Label, AssetId Id)> choices = database is null ? []
                : [.. database.Assets.Where(asset => database.KindOf(asset.Id) == kind && (use is null || _tab.Editor.Assets.IsMaterialFor(asset.Id, use.Value)))
                    .Select(asset => (Path.GetFileNameWithoutExtension(asset.Path), asset.Id))
                    .OrderBy(choice => choice.Item1, StringComparer.OrdinalIgnoreCase)];
            if (!held.IsNone && choices.All(choice => choice.Id != held))
            {
                // One that's there but doesn't work here keeps its name.
                choices.Insert(0, (database?.Find(held) is { } entry ? Path.GetFileNameWithoutExtension(entry.Path) : "Missing", held));
            }
            if (_is2D || held.IsNone)
            {
                choices.Insert(0, ("None", AssetId.None));
            }
            ids = [.. choices.Select(choice => choice.Id)];
            box.Options = [.. choices.Select(choice => choice.Label)];
            box.SelectedIndex = ids.IndexOf(held);
        }
        void Refill(AssetId held)
        {
            bool showing = _showing;
            _showing = true;
            List(held);
            _showing = showing;
        }
        box.Opening += _ => Refill(_shown is null ? AssetId.None : get(_shown));
        box.SelectionChanged += b =>
        {
            if (!_showing && b.SelectedIndex >= 0)
            {
                AssetId chosen = ids[b.SelectedIndex];
                Edit("", one => set(one, chosen), title);
            }
        };
        _show.Add(one =>
        {
            if (box.SelectedIndex < 0 || ids[box.SelectedIndex] != get(one))
            {
                Refill(get(one));
            }
        });
        Value(label, tip, box);
    }
}
