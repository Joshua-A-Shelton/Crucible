using Crucible.Animation;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Serialization;

namespace Crucible.Editor;

/// <summary>
/// The manual's component reference tables, made from the components
/// themselves (docs/manual/): each component's category, description, what
/// it requires, and a table of its properties with their types, defaults,
/// ranges, and when the Inspector shows them, read from the same metadata
/// the Inspector uses, so the tables can't drift from the code.
/// <para>
/// Run with <c>--game-arg write-manual-reference=&lt;docs/manual&gt;</c> to
/// rewrite every block between <c>&lt;!-- reference: Name --&gt;</c> and
/// <c>&lt;!-- /reference --&gt;</c> in the manual's pages, or
/// <c>check-manual-reference=&lt;docs/manual&gt;</c> (CTest's
/// manual.reference) to fail when one is stale, a component has no block,
/// or a block names no component. Both make a project with every official
/// plugin in <c>manual-project=&lt;folder&gt;</c>, so the plugins'
/// components are there too; <c>manual-dump=&lt;file&gt;</c> also writes
/// every block to one file.
/// </para>
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed partial class ManualReference : GameSystem
{
    private const string JitOnly = "The editor runs JIT only (ADR 0016).";

    private IEnumerator<int>? _script;
    private int _wait;
    private string _manual = "";
    private bool _write;
    private string? _project;
    private string? _dump;
    private bool _failed;

    public override void Start(FrameContext context)
    {
        if (context.GameArguments.TryGetValue("write-manual-reference", out string? write))
        {
            (_manual, _write) = (write, true);
        }
        else if (context.GameArguments.TryGetValue("check-manual-reference", out string? check))
        {
            (_manual, _write) = (check, false);
        }
        else
        {
            Enabled = false;
            return;
        }
        _manual = Path.GetFullPath(_manual);
        _project = context.GameArguments.GetValueOrDefault("manual-project");
        _dump = context.GameArguments.GetValueOrDefault("manual-dump");
        _script = Script().GetEnumerator();
        _wait = 3;
    }

    public override void Run(FrameContext context)
    {
        if (_script is null || _wait-- > 0)
        {
            return;
        }
        try
        {
            if (_script.MoveNext())
            {
                _wait = _script.Current;
                return;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Fail($"FAILED: {exception.Message}");
        }
        _script = null;
        context.QuitRequested = true;
    }

    private void Fail(string message)
    {
        _failed = true;
        Console.WriteLine($"ManualReference: {message}");
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        // A project with every official plugin, so their components register.
        if (_project is not null)
        {
            string folder = Path.GetFullPath(_project);
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
            string[] official = [.. shell.AvailableOfficialPlugins().Select(plugin => plugin.Name)];
            string file = Crucible.Assets.Project.Create(folder, "ManualReference", official).ProjectFilePath;
            shell.OpenProject(file);
        }
        // Until the components stop arriving (plugins load as the project opens).
        int count = -1, steady = 0;
        for (int frame = 0; frame < 1200 && steady < 30; ++frame)
        {
            int now = SavedComponents.All().Length;
            steady = now == count ? steady + 1 : 0;
            count = now;
            yield return 1;
        }

        Dictionary<string, string> blocks = new(StringComparer.Ordinal);
        foreach (SavedComponent saved in SavedComponents.All().OrderBy(saved => saved.Name, StringComparer.Ordinal))
        {
            blocks[saved.Name] = Block(saved);
        }
        if (_dump is not null)
        {
            StringBuilder all = new();
            foreach ((string name, string block) in blocks)
            {
                all.Append(CultureInfo.InvariantCulture, $"<!-- reference: {name} -->\n{block}<!-- /reference -->\n\n");
            }
            File.WriteAllText(_dump, all.ToString());
        }

        HashSet<string> placed = new(StringComparer.Ordinal);
        int stale = 0;
        string[] pages = Directory.Exists(_manual)
            ? [.. Directory.EnumerateFiles(_manual, "*.md", SearchOption.AllDirectories).Order(StringComparer.Ordinal)]
            : [];
        foreach (string page in pages)
        {
            string text = File.ReadAllText(page).ReplaceLineEndings("\n");
            string relative = Path.GetRelativePath(_manual, page);
            string updated = Marker().Replace(text, match =>
            {
                if (match.Groups["fence"].Success)
                {
                    return match.Value;
                }
                string name = match.Groups["name"].Value;
                if (!blocks.TryGetValue(name, out string? block))
                {
                    Fail($"FAILED: {relative} has a block for {name}, which isn't a component");
                    return match.Value;
                }
                if (!placed.Add(name))
                {
                    Fail($"FAILED: {relative} has a second block for {name}");
                }
                return $"<!-- reference: {name} -->\n{block}<!-- /reference -->";
            });
            if (updated != text)
            {
                ++stale;
                if (_write)
                {
                    File.WriteAllText(page, updated);
                }
                else
                {
                    Fail($"FAILED: {relative} is out of date: write-manual-reference rewrites it");
                }
            }
        }
        string[] missing = [.. blocks.Keys.Where(name => !placed.Contains(name))];
        if (missing.Length > 0)
        {
            Fail($"FAILED: {missing.Length} components have no reference block: {string.Join(", ", missing)}");
        }
        Console.WriteLine(_failed
            ? $"ManualReference: {blocks.Count} components, {placed.Count} placed"
            : _write
                ? $"ManualReference: wrote {stale} pages; all {blocks.Count} components placed"
                : $"ManualReference: all {blocks.Count} components current");
    }

    // A block's markers, or a fenced code block, matched first so markers shown as examples are left alone.
    [GeneratedRegex(@"(?<fence>^```.*?^```)|<!-- reference: (?<name>[^ ]+) -->\n.*?<!-- /reference -->",
        RegexOptions.Singleline | RegexOptions.Multiline)]
    private static partial Regex Marker();

    // The block: a summary line, then the property table.
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = JitOnly)]
    private static string Block(SavedComponent saved)
    {
        Type type = saved.Type;
        StringBuilder text = new();
        string category = type.GetCustomAttribute<CategoryAttribute>()?.Category is { Length: > 0 } named
            ? named
            : type.Assembly.GetName().Name ?? "Other";
        text.Append(CultureInfo.InvariantCulture, $"**`{saved.Name}`** · {category} · from `{type.Assembly.GetName().Name}`");
        text.Append('\n');
        if (type.GetCustomAttribute<DescriptionAttribute>()?.Description is { Length: > 0 } description)
        {
            text.Append(CultureInfo.InvariantCulture, $"\n> {description}\n");
        }
        if (type.GetCustomAttribute<RequiresComponentsAttribute>() is { } requires)
        {
            text.Append(CultureInfo.InvariantCulture,
                $"\nRequires: {string.Join(", ", requires.Components.Select(required => $"`{required.Name}`"))} (added with it, kept while it's there).\n");
        }
        foreach (HoldsFieldAttribute holds in type.GetCustomAttributes<HoldsFieldAttribute>())
        {
            text.Append(CultureInfo.InvariantCulture,
                $"\nHolds `{holds.Component.Name}.{holds.Field}` at `{holds.Value}` while it's on the entity.\n");
        }
        IReadOnlyList<SerializedField> fields = saved.Fields;
        if (fields.Count == 0)
        {
            text.Append("\nA tag: it has no properties; being on the entity is what it says.\n");
            return text.ToString();
        }
        JsonObject defaults = Defaults(saved);
        text.Append("\n| Property | Inspector | Type | Default | Notes |\n|---|---|---|---|---|\n");
        foreach (SerializedField field in fields)
        {
            Row(text, field, field.Name, defaults[field.Name]);
        }
        return text.ToString();
    }

    private static void Row(StringBuilder text, SerializedField field, string path, JsonNode? value)
    {
        text.Append(CultureInfo.InvariantCulture,
            $"| `{path}` | {Cell(field.Label ?? InspectorPanel.Pretty(field.Name))} | {Cell(TypeOf(field))} | {Cell(DefaultText(field, value))} | {Cell(Notes(field))} |\n");
        // An inline object's members follow, by their paths.
        if (field.Kind == FieldKind.Serialized)
        {
            foreach (SerializedField inner in field.Fields)
            {
                Row(text, inner, $"{path}.{inner.Name}", (value as JsonObject)?[inner.Name]);
            }
        }
    }

    private static string Cell(string text) => text.Replace("|", "\\|", StringComparison.Ordinal).ReplaceLineEndings(" ");

    // What a new one holds: an empty object read as Add Component does
    // (Transform starts at identity, as the editor gives it).
    private static JsonObject Defaults(SavedComponent saved)
    {
        World world = new();
        try
        {
            Entity entity = world.CreateEntity();
            if (saved.Type == typeof(Crucible.Scenes.LocalTransform))
            {
                world.Set(entity, Crucible.Scenes.LocalTransform.Identity);
            }
            else
            {
                SceneIds.Write(world, entity, saved.Name, new JsonObject());
            }
            return SceneIds.Read(world, entity, saved.Name) as JsonObject ?? [];
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or ArgumentException)
        {
            return [];
        }
        finally
        {
            world.Dispose();
        }
    }

    private static string TypeOf(SerializedField field) => field.Kind switch
    {
        FieldKind.Boolean => "bool",
        FieldKind.Byte => "byte",
        FieldKind.SByte => "sbyte",
        FieldKind.Int16 => "short",
        FieldKind.UInt16 => "ushort",
        FieldKind.Int32 => field.IsLayers ? "layer mask" : "int",
        FieldKind.UInt32 => field.IsLayers ? "layer mask" : "uint",
        FieldKind.Int64 => "long",
        FieldKind.UInt64 => "ulong",
        FieldKind.Single => "float",
        FieldKind.Double => "double",
        FieldKind.String => "string",
        FieldKind.Guid => "GUID",
        FieldKind.AssetId when field.MaterialFor is { } use => $"asset ({string.Join(", ", field.AssetKinds)}, `MaterialUse.{use}`)",
        FieldKind.AssetId => field.AssetKinds.Count > 0 ? $"asset ({string.Join(", ", field.AssetKinds)})" : "asset",
        FieldKind.Entity => field.EntityComponents.Count > 0
            ? $"entity (with {string.Join(", ", field.EntityComponents)})"
            : "entity",
        FieldKind.Vector2 => "Vector2",
        FieldKind.Vector3 => field.IsColor ? "colour (RGB)" : "Vector3",
        FieldKind.Vector4 => field.IsColor ? "colour (RGBA)" : "Vector4",
        FieldKind.Quaternion => "rotation (quaternion; degrees in the Inspector)",
        FieldKind.Matrix4x4 => "Matrix4x4",
        FieldKind.Enum => $"enum: {string.Join(", ", field.EnumNames)}",
        FieldKind.Nullable => $"optional {TypeOf(field.Element!)}",
        FieldKind.Array or FieldKind.List => $"list of {TypeOf(field.Element!)}",
        FieldKind.FixedArray => $"{TypeOf(field.Element!)} × {field.FixedLength}",
        FieldKind.Dictionary => $"map of {TypeOf(field.Element!)}",
        FieldKind.Serialized when CurveField.IsCurve(field) => $"curve, up to {SmallCurve.MostPoints} points",
        FieldKind.Serialized when CurveField.IsRamp(field) => $"color ramp, up to {SmallColorRamp.MostStops} stops",
        FieldKind.Serialized => "object (members below)",
        _ => field.Kind.ToString(),
    };

    private static string DefaultText(SerializedField field, JsonNode? value) => value switch
    {
        JsonValue mask when field.IsLayers && mask.ToJsonString() is var bits => bits switch
        {
            "0" => "none",
            "4294967295" or "-1" => "all layers",
            _ => $"`{bits}`",
        },
        null => field.Kind is FieldKind.Nullable or FieldKind.Serialized ? "none" : "—",
        JsonObject when field.Kind == FieldKind.Serialized => "",
        JsonValue plain when plain.TryGetValue(out string? text) => field.Kind switch
        {
            FieldKind.AssetId or FieldKind.Guid when text.Trim('0', '-').Length == 0 => "none",
            FieldKind.String when text.Length == 0 => "empty",
            FieldKind.String => $"`\"{text}\"`",
            _ => $"`{text}`",
        },
        JsonArray { Count: 0 } => "empty",
        _ => $"`{value.ToJsonString()}`",
    };

    private static string Notes(SerializedField field)
    {
        List<string> notes = [];
        if (field.Header is { Length: > 0 } header)
        {
            notes.Add($"under \"{header}\"");
        }
        if (field.Section is { Length: > 0 } section)
        {
            notes.Add($"under \"{section}\"");
        }
        // Left out when the field's own comment starts with its range ("-1 to 1, around mid-gray").
        string range = $"{Number(field.Min)} to {Number(field.Max)}";
        if (field.HasRange && !(field.Tooltip ?? "").StartsWith(range, StringComparison.OrdinalIgnoreCase))
        {
            notes.Add(range);
        }
        if (field.ShownWhen is { } when)
        {
            notes.Add($"shown when `{when}` is {string.Join(" or ", field.ShownWhenValues.Select(value => $"`{value}`"))}");
        }
        if (field.IsBoneName)
        {
            notes.Add("a bone's name (picked from the skeleton)");
        }
        if (field.IsAnimationWindowName)
        {
            notes.Add("an animation window's name");
        }
        if (field.IsSortingLayer)
        {
            notes.Add("a sorting layer");
        }
        if (field.MeshOf is { } mesh)
        {
            notes.Add($"a mesh of `{mesh}`");
        }
        if (field.NeedsSkeleton)
        {
            notes.Add("needs a skeleton");
        }
        if (field.Drawer is { } drawer)
        {
            notes.Add($"drawn by \"{drawer}\"");
        }
        if (field.Tooltip is { Length: > 0 } tooltip)
        {
            notes.Add(tooltip);
        }
        return string.Join("; ", notes);
    }

    private static string Number(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
