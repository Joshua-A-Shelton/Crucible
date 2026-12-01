using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Crucible.Binary;
using Crucible.Input;
using Crucible.Platform;
using Crucible.Serialization;

namespace Crucible.Assets.Importers;

/// <summary>An input asset has no import settings: everything is in the file.</summary>
[Serialized]
public partial class InputImportSettings;

/// <summary>
/// Imports a game's input actions (ADR 0141): an authored <c>.crinput</c>
/// (JSON with its GUID inside) into a <c>.crinp</c>, an INPT file
/// (crucible/Input.h) the core loads. Checked so a mistake fails the import
/// saying where.
/// </summary>
/// <remarks>
/// <code>
/// {
///   "$guid": "…",
///   "Sets": [
///     { "Name": "Gameplay", "Enabled": true, "Actions": [
///       { "Name": "Move", "Kind": "Vector", "Bindings": [
///         { "Key": "W", "Part": "Up" }, { "Key": "S", "Part": "Down" },
///         { "Key": "A", "Part": "Left" }, { "Key": "D", "Part": "Right" },
///         { "Stick": "Left", "DeadZone": 0.2 } ] },
///       { "Name": "Jump", "Bindings": [ { "Key": "Space" }, { "Button": "South" } ] },
///       { "Name": "Save", "Bindings": [ { "Key": "S", "Modifiers": [ "Ctrl" ] } ] },
///       { "Name": "Zoom", "Kind": "Axis", "Bindings": [ { "Wheel": "Y" }, { "Axis": "RightTrigger" } ] },
///       { "Name": "Look", "Kind": "Vector", "Bindings": [ { "Mouse": "Motion", "Scale": 0.1 }, { "Stick": "Right" } ] } ] }
///   ]
/// }
/// </code>
/// A binding reads one of: <c>Key</c> (a key's name: "W", "Space",
/// "LeftShift", "F5"), <c>MouseButton</c> ("Left", "Middle", "Right", "X1",
/// "X2"), <c>Mouse</c> ("Motion", "MotionX", "MotionY"), <c>Wheel</c>
/// ("Both", "X", "Y"), <c>Button</c> (a GamepadButton: "South", "Start",
/// "DpadUp"), <c>Axis</c> (a GamepadAxis: "LeftX", "RightTrigger"), or
/// <c>Stick</c> ("Left", "Right"). Each may add <c>Part</c> (Up, Down,
/// Left, Right), <c>Modifiers</c> (Shift, Ctrl, Alt, Gui), <c>DeadZone</c>,
/// <c>OuterZone</c>, <c>Threshold</c>, <c>Scale</c>, and <c>Invert</c>. An
/// action's <c>Kind</c> is Digital (the default), Axis, or Vector; a set is
/// enabled from the start unless it says <c>"Enabled": false</c>.
/// </remarks>
public sealed class InputImporter : Importer<InputImportSettings>
{
    public static readonly uint Kind = Tag.Of("INPT");
    public const uint KindVersion = 1; // as inputFileVersion
    public const string FileExtension = ".crinput";

    public override string Name => "Input";

    public override bool IsText => true;

    public override string? Icon => "gamepad-2";

    public override int Version => 1;

    public override IReadOnlyList<string> Extensions => [FileExtension];

    public override string OutputExtension => ".crinp";

    public override void Import(ImportContext context, InputImportSettings settings)
    {
        using JsonDocument document = JsonDocument.Parse(context.ReadSource());
        ImportedFileWriter output = context.CreateOutput(Kind, KindVersion);
        foreach ((string tag, byte[] bytes) in Build(document.RootElement))
        {
            output.Add(Tag.Of(tag), 1, bytes);
        }
    }

    /// <summary>The INPT file's sections from a .crinput's JSON; throws, saying where, if it's wrong.</summary>
    public static IReadOnlyList<(string Tag, byte[] Bytes)> Build(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Sets", out JsonElement sets) ||
            sets.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("an input asset is an object with Sets, an array");
        }
        List<InputSetRecord> setRecords = [];
        List<InputActionRecord> actionRecords = [];
        List<Binding> bindings = [];
        StringBuilder names = new();
        HashSet<string> setNames = new(StringComparer.Ordinal), actionNames = new(StringComparer.Ordinal);
        (uint Offset, uint Length) Name(string name)
        {
            uint offset = (uint)Encoding.UTF8.GetByteCount(names.ToString());
            names.Append(name);
            return (offset, (uint)Encoding.UTF8.GetByteCount(name));
        }
        foreach (JsonElement set in sets.EnumerateArray())
        {
            string setName = Text(set, "Name", $"set {setRecords.Count + 1}");
            string where = $"the set {setName}";
            if (!setNames.Add(setName))
            {
                throw new InvalidDataException($"{where} is named twice");
            }
            (uint offset, uint length) = Name(setName);
            bool enabled = !set.TryGetProperty("Enabled", out JsonElement on) || on.ValueKind != JsonValueKind.False;
            setRecords.Add(new InputSetRecord { NameOffset = offset, NameLength = length, Enabled = enabled ? 1u : 0u });
            if (!set.TryGetProperty("Actions", out JsonElement actions) || actions.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidDataException($"{where} has no Actions array");
            }
            foreach (JsonElement action in actions.EnumerateArray())
            {
                string actionName = Text(action, "Name", $"an action of {where}");
                string at = $"the action {actionName} ({where})";
                if (!actionNames.Add(actionName))
                {
                    throw new InvalidDataException($"{at} is named twice: action names are the asset's, across sets");
                }
                ActionKind kind = action.TryGetProperty("Kind", out JsonElement k)
                    ? Enum.TryParse(k.GetString(), out ActionKind parsed) ? parsed
                    : throw new InvalidDataException($"{at}: Kind is Digital, Axis, or Vector, not {k}")
                    : ActionKind.Digital;
                (uint nameOffset, uint nameLength) = Name(actionName);
                uint first = (uint)bindings.Count;
                if (action.TryGetProperty("Bindings", out JsonElement list))
                {
                    if (list.ValueKind != JsonValueKind.Array)
                    {
                        throw new InvalidDataException($"{at}: Bindings is an array");
                    }
                    int index = 0;
                    foreach (JsonElement binding in list.EnumerateArray())
                    {
                        bindings.Add(ReadBinding(binding, $"{at}, binding {++index}"));
                    }
                }
                actionRecords.Add(new InputActionRecord
                {
                    Set = (uint)setRecords.Count - 1,
                    Kind = kind,
                    NameOffset = nameOffset,
                    NameLength = nameLength,
                    FirstBinding = first,
                    BindingCount = (uint)bindings.Count - first,
                });
            }
        }
        byte[] nameBytes = Encoding.UTF8.GetBytes(names.ToString());
        InputFileInfo info = new()
        {
            SetCount = (uint)setRecords.Count,
            ActionCount = (uint)actionRecords.Count,
            BindingCount = (uint)bindings.Count,
            NameBytes = (uint)nameBytes.Length,
        };
        return
        [
            ("INFO", MemoryMarshal.AsBytes(new ReadOnlySpan<InputFileInfo>(in info)).ToArray()),
            ("SETS", MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(setRecords)).ToArray()),
            ("ACTS", MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(actionRecords)).ToArray()),
            ("BIND", MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(bindings)).ToArray()),
            ("NAME", nameBytes),
        ];
    }

    /// <summary>One binding from its JSON; throws, saying where, if it's wrong.</summary>
    public static Binding ReadBinding(JsonElement binding, string where)
    {
        if (binding.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"{where} is an object");
        }
        Binding result = new();
        int sources = 0;
        if (binding.TryGetProperty("Key", out JsonElement key))
        {
            ++sources;
            result.Source = BindingSource.Key;
            result.Code = Keys.TryGetValue(key.GetString() ?? "", out int scancode) ? scancode
                : throw new InvalidDataException($"{where}: there's no key {key}");
        }
        if (binding.TryGetProperty("MouseButton", out JsonElement mouseButton))
        {
            ++sources;
            result.Source = BindingSource.MouseButton;
            result.Code = mouseButton.GetString() switch
            {
                "Left" => 1,
                "Middle" => 2,
                "Right" => 3,
                "X1" => 4,
                "X2" => 5,
                _ => throw new InvalidDataException($"{where}: MouseButton is Left, Middle, Right, X1, or X2, not {mouseButton}"),
            };
        }
        if (binding.TryGetProperty("Mouse", out JsonElement mouse))
        {
            ++sources;
            result.Source = BindingSource.MouseMotion;
            result.Code = mouse.GetString() switch
            {
                "Motion" => 0,
                "MotionX" => 1,
                "MotionY" => 2,
                _ => throw new InvalidDataException($"{where}: Mouse is Motion, MotionX, or MotionY, not {mouse}"),
            };
        }
        if (binding.TryGetProperty("Wheel", out JsonElement wheel))
        {
            ++sources;
            result.Source = BindingSource.MouseWheel;
            result.Code = wheel.GetString() switch
            {
                "Both" => 0,
                "X" => 1,
                "Y" => 2,
                _ => throw new InvalidDataException($"{where}: Wheel is Both, X, or Y, not {wheel}"),
            };
        }
        if (binding.TryGetProperty("Button", out JsonElement button))
        {
            ++sources;
            result.Source = BindingSource.GamepadButton;
            result.Code = Enum.TryParse(button.GetString(), out GamepadButton parsed) && Enum.IsDefined(parsed) ? (int)parsed
                : throw new InvalidDataException($"{where}: there's no gamepad button {button}");
        }
        if (binding.TryGetProperty("Axis", out JsonElement axis))
        {
            ++sources;
            result.Source = BindingSource.GamepadAxis;
            result.Code = Enum.TryParse(axis.GetString(), out GamepadAxis parsed) && Enum.IsDefined(parsed) ? (int)parsed
                : throw new InvalidDataException($"{where}: there's no gamepad axis {axis}");
        }
        if (binding.TryGetProperty("Stick", out JsonElement stick))
        {
            ++sources;
            result.Source = BindingSource.GamepadStick;
            result.Code = stick.GetString() switch
            {
                "Left" => 0,
                "Right" => 1,
                _ => throw new InvalidDataException($"{where}: Stick is Left or Right, not {stick}"),
            };
        }
        if (sources != 1)
        {
            throw new InvalidDataException(
                $"{where} reads one of Key, MouseButton, Mouse, Wheel, Button, Axis, or Stick ({sources} given)");
        }
        if (binding.TryGetProperty("Part", out JsonElement part))
        {
            result.Part = Enum.TryParse(part.GetString(), out CompositePart parsed) && parsed != CompositePart.None ? parsed
                : throw new InvalidDataException($"{where}: Part is Up, Down, Left, or Right, not {part}");
        }
        if (binding.TryGetProperty("Modifiers", out JsonElement modifiers))
        {
            foreach (JsonElement modifier in modifiers.EnumerateArray())
            {
                result.Modifiers |= modifier.GetString() switch
                {
                    "Shift" => (uint)KeyModifiers.Shift,
                    "Ctrl" => (uint)KeyModifiers.Ctrl,
                    "Alt" => (uint)KeyModifiers.Alt,
                    "Gui" => (uint)KeyModifiers.Gui,
                    _ => throw new InvalidDataException($"{where}: a modifier is Shift, Ctrl, Alt, or Gui, not {modifier}"),
                };
            }
        }
        result.DeadZone = Number(binding, "DeadZone", where, 0, 0.99f);
        result.OuterZone = Number(binding, "OuterZone", where, 0, 1);
        result.Threshold = Number(binding, "Threshold", where, 0, 1);
        result.Scale = Number(binding, "Scale", where, -1000, 1000);
        result.Invert = binding.TryGetProperty("Invert", out JsonElement invert) && invert.ValueKind == JsonValueKind.True;
        if (result.OuterZone > 0 && result.OuterZone <= result.DeadZone)
        {
            throw new InvalidDataException($"{where}: OuterZone is past DeadZone");
        }
        return result;
    }

    private static string Text(JsonElement element, string property, string where) =>
        element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String &&
        value.GetString() is { Length: > 0 } text
            ? text
            : throw new InvalidDataException($"{where} has no {property}");

    private static float Number(JsonElement element, string property, string where, float min, float max)
    {
        if (!element.TryGetProperty(property, out JsonElement value))
        {
            return 0;
        }
        float number = value.ValueKind == JsonValueKind.Number ? value.GetSingle()
            : throw new InvalidDataException($"{where}: {property} is a number");
        return number >= min && number <= max ? number
            : throw new InvalidDataException($"{where}: {property} is from {min} to {max}, not {number}");
    }

    /// <summary>Keys by name, as SDL's scancodes (USB's key numbers): where a key is, whatever the layout.</summary>
    public static readonly IReadOnlyDictionary<string, int> Keys = BuildKeys();

    private static Dictionary<string, int> BuildKeys()
    {
        Dictionary<string, int> keys = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < 26; ++i)
        {
            keys[((char)('A' + i)).ToString()] = 4 + i;
        }
        for (int i = 1; i <= 9; ++i)
        {
            keys[i.ToString(System.Globalization.CultureInfo.InvariantCulture)] = 29 + i;
            keys["Keypad" + i] = 88 + i;
        }
        keys["0"] = 39;
        keys["Keypad0"] = 98;
        for (int i = 1; i <= 12; ++i)
        {
            keys["F" + i] = 57 + i;
        }
        (string Name, int Code)[] named =
        [
            ("Return", 40), ("Enter", 40), ("Escape", 41), ("Backspace", 42), ("Tab", 43), ("Space", 44),
            ("Minus", 45), ("Equals", 46), ("LeftBracket", 47), ("RightBracket", 48), ("Backslash", 49),
            ("Semicolon", 51), ("Apostrophe", 52), ("Grave", 53), ("Comma", 54), ("Period", 55), ("Slash", 56),
            ("CapsLock", 57), ("PrintScreen", 70), ("ScrollLock", 71), ("Pause", 72), ("Insert", 73), ("Home", 74),
            ("PageUp", 75), ("Delete", 76), ("End", 77), ("PageDown", 78), ("Right", 79), ("Left", 80), ("Down", 81),
            ("Up", 82), ("KeypadEnter", 88), ("LeftCtrl", 224), ("LeftShift", 225), ("LeftAlt", 226), ("LeftGui", 227),
            ("RightCtrl", 228), ("RightShift", 229), ("RightAlt", 230), ("RightGui", 231),
        ];
        foreach ((string name, int code) in named)
        {
            keys[name] = code;
        }
        return keys;
    }
}
