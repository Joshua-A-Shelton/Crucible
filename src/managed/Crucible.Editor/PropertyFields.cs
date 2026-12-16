using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Crucible.Assets;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// The typed fields the UI editors show a property's JSON value in (ADRs
/// 0167, 0173): numbers, toggles, text, choices, colours, thicknesses and
/// vectors, asset pickers, else the raw JSON; each writes back as the file
/// writes it. The UI Layout Editor's and the UI Theme Editor's.
/// </summary>
internal static class PropertyFields
{
    // A property's field: whatever it holds, written back as the file writes it.
    public static UIElement Field(Shell shell, string name, JsonElement value, LayoutValueKind kind, string[] choices, string assetKind,
        Action<JsonElement> Write)
    {
        switch (kind)
        {
            case LayoutValueKind.Number or LayoutValueKind.Integer when value.ValueKind == JsonValueKind.Number:
            {
                bool whole = kind == LayoutValueKind.Integer;
                NumberField field = new() { Minimum = -1e6, Maximum = 1e6, Step = whole ? 1 : 1, Value = value.GetDouble(), Width = float.NaN };
                field.ValueChanged += f => Write(Json(writer =>
                {
                    if (whole)
                    {
                        writer.WriteNumberValue((int)Math.Round(f.Value));
                    }
                    else
                    {
                        writer.WriteNumberValue(Math.Round(f.Value, 4));
                    }
                }));
                return field;
            }
            case LayoutValueKind.Bool when value.ValueKind is JsonValueKind.True or JsonValueKind.False:
            {
                Toggle toggle = new() { IsOn = value.GetBoolean(), VerticalAlignment = VerticalAlignment.Center };
                toggle.Changed += t => Write(Json(writer => writer.WriteBooleanValue(t.IsOn)));
                return toggle;
            }
            case LayoutValueKind.Text when value.ValueKind == JsonValueKind.String:
            {
                TextField field = new() { Text = value.GetString()!, MinWidth = 0 };
                field.Committed += f => Write(Json(writer => writer.WriteStringValue(f.Text)));
                return field;
            }
            case LayoutValueKind.TextList when value.ValueKind == JsonValueKind.Array:
            {
                TextField field = new()
                {
                    Text = string.Join('\n', value.EnumerateArray().Select(item => item.ToString())), Multiline = true, MinWidth = 0,
                    ToolTip = "One a line",
                };
                field.Committed += f => Write(Json(writer =>
                {
                    writer.WriteStartArray();
                    foreach (string line in f.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        writer.WriteStringValue(line);
                    }
                    writer.WriteEndArray();
                }));
                return field;
            }
            case LayoutValueKind.Enum when value.ValueKind == JsonValueKind.String:
                return Choice(choices, value.GetString()!, chosen => Write(Json(writer => writer.WriteStringValue(chosen))));
            case LayoutValueKind.Color:
            {
                Vector4 color;
                try
                {
                    color = StyleValues.ReadColor(value);
                }
                catch (InvalidDataException)
                {
                    break;
                }
                ColorField field = new() { HasAlpha = true, Color = Linear(color), HorizontalAlignment = HorizontalAlignment.Stretch };
                field.ColorChanged += f => Write(Json(writer => writer.WriteStringValue(Hex(Srgb(f.Color)))));
                return field;
            }
            case LayoutValueKind.Thickness or LayoutValueKind.Vector2 or LayoutValueKind.Vector4:
            {
                int count = kind == LayoutValueKind.Vector2 ? 2 : 4;
                float[]? numbers = kind == LayoutValueKind.Thickness ? ThicknessNumbers(value) : Numbers(value, count);
                if (numbers is null)
                {
                    break;
                }
                return Numbers(numbers, edited => Write(Json(writer =>
                {
                    writer.WriteStartArray();
                    foreach (float number in edited)
                    {
                        writer.WriteNumberValue(Math.Round(number, 4));
                    }
                    writer.WriteEndArray();
                })));
            }
            case LayoutValueKind.Asset when value.ValueKind == JsonValueKind.String:
                return AssetChoice(shell, assetKind, AssetId.TryParse(value.GetString(), out AssetId held) ? held : AssetId.None,
                    chosen => Write(Json(writer => writer.WriteStringValue(chosen.ToString()))));
            case LayoutValueKind.GridLengths when value.ValueKind == JsonValueKind.Array:
            {
                TextField field = new()
                {
                    Text = string.Join(", ", value.EnumerateArray().Select(item => item.ToString())), MinWidth = 0,
                    ToolTip = "Separated by commas: a size in units, Auto, or a share of what's left (*, 2*)",
                };
                field.Committed += f => Write(Json(writer =>
                {
                    writer.WriteStartArray();
                    foreach (string item in f.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (double.TryParse(item, NumberStyles.Float, CultureInfo.InvariantCulture, out double pixels))
                        {
                            writer.WriteNumberValue(pixels);
                        }
                        else
                        {
                            writer.WriteStringValue(item);
                        }
                    }
                    writer.WriteEndArray();
                }));
                return field;
            }
        }
        // Anything else (or a value of the wrong shape): its JSON, as typed.
        TextField raw = new() { Text = value.GetRawText(), MinWidth = 0, ToolTip = "Its value as JSON" };
        raw.Committed += f =>
        {
            try
            {
                using JsonDocument parsed = JsonDocument.Parse(f.Text);
                Write(parsed.RootElement.Clone());
            }
            catch (JsonException)
            {
                shell.Status($"{name}: that isn't JSON");
                f.Text = value.GetRawText();
            }
        };
        return raw;
    }

    public static UIElement AssetChoice(Shell shell, string kind, AssetId held, Action<AssetId> chosen)
    {
        ComboBox box = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
        List<AssetId> ids = [AssetId.None];
        List<string> labels = ["None"];
        if (shell.Database is { } database)
        {
            foreach (AssetEntry asset in database.Assets.Where(asset => asset.Importer == kind || asset.Id == held).OrderBy(asset => asset.Path, StringComparer.Ordinal))
            {
                ids.Add(asset.Id);
                labels.Add(asset.Path);
            }
        }
        box.Options = labels;
        box.SelectedIndex = ids.IndexOf(held);
        box.SelectionChanged += b =>
        {
            if (b.SelectedIndex >= 0 && ids[b.SelectedIndex] != held)
            {
                chosen(ids[b.SelectedIndex]);
            }
        };
        return box;
    }

    // A starting value for a property just added: what the element has now, where that's known.
    public static JsonElement DefaultOf(LayoutValueKind kind, string[] choices, UIElement? element, string name) => kind switch
    {
        LayoutValueKind.Number => Json(writer => writer.WriteNumberValue(Math.Round(CurrentNumber(element, name), 4))),
        LayoutValueKind.Integer => Json(writer => writer.WriteNumberValue(0)),
        LayoutValueKind.Bool => Json(writer => writer.WriteBooleanValue(true)),
        LayoutValueKind.TextList or LayoutValueKind.GridLengths => Json(writer =>
        {
            writer.WriteStartArray();
            writer.WriteStringValue(kind == LayoutValueKind.GridLengths ? "*" : "Option");
            writer.WriteEndArray();
        }),
        LayoutValueKind.Enum => Json(writer => writer.WriteStringValue(choices.Length > 0 ? choices[0] : "")),
        LayoutValueKind.Color => Json(writer => writer.WriteStringValue("#ffffffff")),
        LayoutValueKind.Thickness => Json(writer => writer.WriteNumberValue(0)),
        LayoutValueKind.Vector2 => Json(writer =>
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(name == "RenderScale" ? 1 : 0);
            writer.WriteNumberValue(name == "RenderScale" ? 1 : 0);
            writer.WriteEndArray();
        }),
        LayoutValueKind.Vector4 => Json(writer =>
        {
            writer.WriteStartArray();
            for (int i = 0; i < 4; ++i)
            {
                writer.WriteNumberValue(0);
            }
            writer.WriteEndArray();
        }),
        LayoutValueKind.Asset => Json(writer => writer.WriteStringValue(AssetId.None.ToString())),
        LayoutValueKind.Anchors => Json(writer => writer.WriteStringValue("Center")),
        _ => Json(writer => writer.WriteStringValue("")),
    };

    // A styled number's value on the element now (its theme's), so adding it changes nothing yet.
    private static double CurrentNumber(UIElement? element, string name) =>
        element is not null && StyledProperty.Find(name) is StyledProperty<float> styled ? element.GetValue(styled) : 0;

    public static JsonElement Json(Action<Utf8JsonWriter> write)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream))
        {
            write(writer);
        }
        using JsonDocument document = JsonDocument.Parse(stream.ToArray());
        return document.RootElement.Clone();
    }


    public static float[]? Numbers(JsonElement value, int count)
    {
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != count ||
            value.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.Number))
        {
            return null;
        }
        return [.. value.EnumerateArray().Select(item => item.GetSingle())];
    }

    public static float[]? ThicknessNumbers(JsonElement value)
    {
        try
        {
            Thickness t = StyleValues.ReadThickness(value);
            return [t.Left, t.Top, t.Right, t.Bottom];
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    // A row of number fields, one per component.
    public static UIElement Numbers(float[] values, Action<float[]> changed)
    {
        Grid grid = new() { ColumnSpacing = 3 };
        float[] edited = [.. values];
        for (int i = 0; i < values.Length; ++i)
        {
            int index = i;
            grid.Columns.Add(GridLength.Star());
            NumberField field = new() { Minimum = -1e6, Maximum = 1e6, Step = 1, Value = values[i], Width = float.NaN, MinWidth = 0 };
            field.ValueChanged += f =>
            {
                edited[index] = (float)f.Value;
                changed(edited);
            };
            Grid.SetColumn(field, i);
            grid.Add(field);
        }
        return grid;
    }

    public static ComboBox Choice(string[] options, string current, Action<string> chosen)
    {
        ComboBox box = new() { Options = options, SelectedIndex = Array.IndexOf(options, current), HorizontalAlignment = HorizontalAlignment.Stretch };
        box.SelectionChanged += b =>
        {
            if (b.SelectedIndex >= 0 && options[b.SelectedIndex] != current)
            {
                chosen(options[b.SelectedIndex]);
            }
        };
        return box;
    }

    public static Vector4 Linear(Vector4 srgb) => new(ToLinear(srgb.X), ToLinear(srgb.Y), ToLinear(srgb.Z), srgb.W);

    public static Vector4 Srgb(Vector4 linear) => new(ToSrgb(linear.X), ToSrgb(linear.Y), ToSrgb(linear.Z), linear.W);

    private static float ToLinear(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    private static float ToSrgb(float c)
    {
        c = Math.Clamp(c, 0, 1);
        return c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1 / 2.4f) - 0.055f;
    }

    public static string Hex(Vector4 srgb)
    {
        static int Byte(float c) => (int)MathF.Round(Math.Clamp(c, 0, 1) * 255);
        return string.Create(CultureInfo.InvariantCulture, $"#{Byte(srgb.X):x2}{Byte(srgb.Y):x2}{Byte(srgb.Z):x2}{Byte(srgb.W):x2}");
    }

    public static Label Placeholder(string text)
    {
        Label label = new(text) { Wrap = true };
        label.Classes.Add("placeholder");
        return label;
    }

    public static DockPanel Row(string label, UIElement field)
    {
        DockPanel row = new();
        Label name = new(label) { Width = 88, VerticalAlignment = VerticalAlignment.Center, Trimming = TextTrimming.End, ToolTip = label };
        DockPanel.SetDock(name, Dock.Left);
        row.Add(name);
        row.Add(field);
        return row;
    }

}
