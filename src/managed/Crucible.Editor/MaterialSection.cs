using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Assets.Importers;
using Crucible.Ecs;
using Crucible.Render;
using Crucible.Serialization;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// An authored material in the Inspector (ADR 0170): its <c>.crmaterial</c>
/// edited in place. The material's own settings come first (its shader and
/// type, alpha mode, sides), then a row for each of its type's parameters,
/// made from the shader's reflection and drawn by the components' editors,
/// with the hints the shader's attributes give. A parameter the file leaves
/// out shows the shader's default and stays out until changed; Revert takes
/// it out again. Each edit writes the file as one undo step, and the import
/// that follows reloads the material; while a number is dragged, the loaded
/// material changes as it moves and the file is written when the drag ends.
/// </summary>
public sealed class MaterialSection : UIElement
{
    private static readonly JsonSerializerOptions _indented = new() { WriteIndented = true };

    private readonly InspectorPanel _inspector;
    private readonly AssetEntry _asset;
    private readonly StackPanel _settingsList = new() { Spacing = 3 };
    private readonly StackPanel _parameterList = new() { Spacing = 3 };
    private readonly Label _problem = new("") { Wrap = true };
    private readonly List<FieldEditor> _settings = [];
    private readonly List<FieldEditor> _parameters = [];
    private readonly SettingsOwner _settingsOwner;
    private readonly ParametersOwner _parametersOwner;
    private JsonObject _document = [];
    private string _read = ""; // the file's text when last read or written
    private string _shape = ""; // the shader, type, and parameters the rows were made for
    private MaterialTypes.Type? _type;
    private MaterialHandle _loaded;
    private bool _acquired;
    private int _groups; // open edit groups: a drag in progress
    private string? _groupTitle;
    private bool _groupChanged;

    internal MaterialSection(InspectorPanel inspector, AssetEntry asset)
    {
        _inspector = inspector;
        _asset = asset;
        _settingsOwner = new SettingsOwner(this);
        _parametersOwner = new ParametersOwner(this);
        Label title = new("Material") { VerticalAlignment = VerticalAlignment.Center };
        title.Classes.Add("component-title");
        DockPanel header = new();
        header.Classes.Add("component-header");
        header.Add(title);
        _problem.Classes.Add("placeholder");
        StackPanel list = new() { Spacing = 3 };
        list.Classes.Add("component-fields");
        list.Add(_settingsList);
        list.Add(_problem);
        list.Add(_parameterList);
        StackPanel body = new() { Spacing = 4 };
        body.Classes.Add("component");
        body.Add(header);
        body.Add(list);
        AddChild(body);
        Read();
        Update();
    }

    /// <summary>The material asset edited.</summary>
    public AssetId Asset => _asset.Id;

    /// <summary>The material's own settings' editors: Shader, Type, Alpha Mode, Alpha Cutoff, Double Sided.</summary>
    public IReadOnlyList<FieldEditor> Settings => _settings;

    /// <summary>A row for each of the material type's parameters, in the shader's order.</summary>
    public IReadOnlyList<FieldEditor> Parameters => _parameters;

    /// <summary>Why there are no parameters to show (no shader chosen, not imported, no such type); empty when there are.</summary>
    public string Problem => _problem.Text;

    /// <summary>The file as last read or written.</summary>
    internal JsonObject Document => _document;

    internal Shell Shell => _inspector.Shell;

    // For MaterialChecks: what the rows do, without the pointer.
    internal void EditSetting(string name, JsonNode? value) =>
        ((IFieldOwner)_settingsOwner).Edit([name], value, "Edit " + InspectorPanel.Pretty(name));

    internal void EditParameter(string name, JsonNode? value) =>
        ((IFieldOwner)_parametersOwner).Edit([name], value, "Edit " + InspectorPanel.Pretty(name));

    internal void RevertParameter(string name) => ((IFieldOwner)_parametersOwner).Revert(name);

    internal JsonNode? ParameterValue(string name) => _parametersOwner.Shown(name);

    internal bool IsParameterSet(string name) => _parametersOwner.IsSet(name);

    internal void BeginDrag() => BeginGroup();

    internal void EndDrag() => EndGroup();

    protected override void OnDetached(UIRoot root) => Release();

    // ---------------------------------------------------------------------
    // The file
    // ---------------------------------------------------------------------

    // The file read again if it changed and no drag is writing it.
    internal void Reload()
    {
        if (_groups == 0)
        {
            Read();
        }
    }

    private void Read()
    {
        if (Shell.Project is not { } project)
        {
            return;
        }
        string text;
        try
        {
            text = File.ReadAllText(project.FileOf(_asset.Path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return;
        }
        if (text == _read)
        {
            return;
        }
        _read = text;
        try
        {
            _document = JsonNode.Parse(text) as JsonObject ?? [];
        }
        catch (JsonException)
        {
            _document = []; // a hand edit gone wrong: its import says why
        }
    }

    // The document written as one undo step; the import that follows
    // reloads the material.
    private void Write(string title)
    {
        foreach (string part in (string[])["Values", "Textures"])
        {
            if (_document[part] is JsonObject { Count: 0 })
            {
                _document.Remove(part);
            }
        }
        string text = _document.ToJsonString(_indented) + "\n";
        if (text == _read)
        {
            return;
        }
        if (Shell.WriteExtensionFile(_asset.Path, Encoding.UTF8.GetBytes(text), title))
        {
            _read = text;
        }
    }

    private void Edited(string title)
    {
        if (_groups > 0)
        {
            _groupTitle ??= title;
            _groupChanged = true;
            return;
        }
        Write(title);
    }

    private void BeginGroup() => ++_groups;

    private void EndGroup()
    {
        if (_groups == 0 || --_groups > 0)
        {
            return;
        }
        if (_groupChanged)
        {
            Write(_groupTitle ?? "Edit Material");
        }
        _groupTitle = null;
        _groupChanged = false;
    }

    // ---------------------------------------------------------------------
    // The shader and its type
    // ---------------------------------------------------------------------

    private AssetId ShaderId => _document["Shader"] is JsonValue value && value.TryGetValue(out string? text) &&
                                AssetId.TryParse(text, out AssetId id)
        ? id
        : AssetId.None;

    private string TypeName => _document["Type"] is JsonValue value && value.TryGetValue(out string? text) ? text : "";

    private IReadOnlyList<MaterialTypes.Type> TypesOf(AssetId shader) =>
        shader.IsNone || Shell.Database is not { } database ? [] : database.MaterialTypesOf(shader);

    // A shader or type chosen: the type's first if the old one isn't the
    // new shader's, and the values it doesn't have dropped, named in the Log.
    private void Retyped(AssetId shader, string type)
    {
        IReadOnlyList<MaterialTypes.Type> types = TypesOf(shader);
        if (types.Count > 0 && types.All(each => each.Name != type))
        {
            type = types[0].Name;
        }
        _document["Type"] = type;
        MaterialTypes.Type? chosen = types.FirstOrDefault(each => each.Name == type);
        if (chosen is null)
        {
            return;
        }
        List<string> dropped = [];
        // The other kind's settings (ADR 0171), which the importer refuses,
        // and MaxOffset, for one that doesn't move its vertices (ADR 0183).
        foreach (string key in chosen.Kind == MaterialKind.Sprite
                     ? (string[])["AlphaMode", "AlphaCutoff", "DoubleSided", "Outline", "MaxOffset"]
                     : chosen.MovesVertices ? ["BlendMode"] : ["BlendMode", "MaxOffset"])
        {
            if (_document.Remove(key))
            {
                dropped.Add(key);
            }
        }
        foreach (string part in (string[])["Values", "Textures"])
        {
            if (_document[part] is not JsonObject values)
            {
                continue;
            }
            foreach (string name in values.Select(pair => pair.Key).ToList())
            {
                MaterialTypes.Parameter? parameter = chosen.Parameters.FirstOrDefault(each => each.Name == name);
                bool texture = parameter?.Kind == MaterialParameterKind.Texture;
                if (parameter is null || texture != (part == "Textures"))
                {
                    values.Remove(name);
                    dropped.Add(name);
                }
            }
        }
        if (dropped.Count > 0)
        {
            Shell.Log($"{_asset.Path}: {chosen.Name} has no {string.Join(", ", dropped)}, so they were dropped");
        }
    }

    // ---------------------------------------------------------------------
    // Rows
    // ---------------------------------------------------------------------

    internal void Update()
    {
        AssetId shader = ShaderId;
        IReadOnlyList<MaterialTypes.Type> types = TypesOf(shader);
        _type = types.FirstOrDefault(each => each.Name == TypeName);
        string shape = $"{shader}:{string.Join(",", types.Select(each => each.Name))}:{TypeName}:{_type?.Kind}:" +
                       (_type is null ? "" : string.Join(";", _type.Parameters.Select(Shape)));
        if (shape != _shape)
        {
            _shape = shape;
            Build(types);
        }
        _problem.Text = shader.IsNone ? "Choose a material shader"
            : Shell.Database?.ImportedFile(shader) is null ? "Its shader hasn't imported"
            : types.Count == 0 ? "Its shader declares no materials (structs implementing IMaterial or ISpriteMaterial)"
            : _type is null ? $"Its shader has no material {TypeName}"
            : _type.Parameters.Length == 0 ? $"{_type.Name} has no parameters"
            : "";
        _problem.Visibility = _problem.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (FieldEditor editor in _settings)
        {
            string name = editor.Field.Name;
            editor.Update(_settingsOwner.Shown(name), _document.ContainsKey(name) && name is not ("Shader" or "Type"));
            Show(editor, _settingsOwner.Shown);
        }
        foreach (FieldEditor editor in _parameters)
        {
            string name = editor.Field.Name;
            editor.Update(_parametersOwner.Shown(name), _parametersOwner.IsSet(name));
            Show(editor, _parametersOwner.Shown);
        }
    }

    private static void Show(FieldEditor editor, Func<string, JsonNode?> valueOf)
    {
        if (editor.Field.ShownWhen is { } when)
        {
            editor.Visibility = editor.Field.ShownFor(valueOf(when)) ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private static string Shape(MaterialTypes.Parameter parameter) =>
        $"{parameter.Name}/{parameter.Kind}/{parameter.Rows}x{parameter.Columns}[{parameter.ArrayLength}]{parameter.Hints}";

    private void Build(IReadOnlyList<MaterialTypes.Type> types)
    {
        _settingsList.Clear();
        _parameterList.Clear();
        _settings.Clear();
        _parameters.Clear();
        SerializedField[] settings =
        [
            new("Shader", FieldKind.AssetId, assetKinds: [ShaderImporter.FileExtension],
                tooltip: "The material shader: a .slang file declaring materials"),
            new("Type", FieldKind.Enum, enumNames: [.. types.Select(type => type.Name)],
                tooltip: "Which of the shader's materials it is"),
            // A sprite material's (ADR 0171), or a 3D material's.
            .. _type?.Kind == MaterialKind.Sprite
                ? (SerializedField[])
                [
                    new("BlendMode", FieldKind.Enum, enumNames: ["Alpha", "Additive", "Multiply"],
                        tooltip: "Additive: added to what's behind (glows, fire); Multiply: darkens it (shadows)"),
                ]
                :
                [
                    new("AlphaMode", FieldKind.Enum, enumNames: ["Opaque", "Mask", "Blend"],
                        tooltip: "Mask: cut out below Alpha Cutoff (foliage); Blend: see-through, sorted (glass)"),
                    new("AlphaCutoff", FieldKind.Single, min: 0, max: 1, shownWhen: "AlphaMode",
                        shownWhenValues: ["Mask"]),
                    new("DoubleSided", FieldKind.Boolean, tooltip: "Drawn from behind too"),
                    .. _type is { MovesVertices: true }
                        ? (SerializedField[])
                        [
                            new("MaxOffset", FieldKind.Single, min: 0, max: float.MaxValue,
                                tooltip: "The furthest it moves a vertex, in meters. Too small, and things vanish at the screen's edge"),
                        ]
                        : [],
                ],
        ];
        foreach (SerializedField field in settings)
        {
            FieldEditor editor = new(_settingsOwner, field, InspectorPanel.Pretty(field.Name), [field.Name]);
            _settings.Add(editor);
            _settingsList.Add(editor);
        }
        foreach (MaterialTypes.Parameter parameter in _type?.Parameters ?? [])
        {
            SerializedField field = FieldOf(parameter);
            if (field.Header is { } heading)
            {
                Label label = new(heading);
                label.Classes.Add("field-header");
                _parameterList.Add(label);
            }
            FieldEditor editor = new(_parametersOwner, field, field.Label ?? InspectorPanel.Pretty(field.Name), [field.Name]);
            _parameters.Add(editor);
            _parameterList.Add(editor);
        }
    }

    // A parameter as a field the components' editors draw, its hints from
    // the shader's attributes.
    internal static SerializedField FieldOf(MaterialTypes.Parameter parameter)
    {
        JsonObject hints = parameter.Hints.Length > 0 && JsonNode.Parse(parameter.Hints) is JsonObject parsed ? parsed : [];
        string? Text(string key) => hints[key] is JsonValue value && value.TryGetValue(out string? text) ? text : null;
        JsonArray? bounds = hints["Range"] as JsonArray ?? hints["Limits"] as JsonArray;
        float min = bounds is { Count: 2 } ? bounds[0]!.GetValue<float>() : float.NaN;
        float max = bounds is { Count: 2 } ? bounds[1]!.GetValue<float>() : float.NaN;
        string[] shown = hints["ShownWhen"] is JsonArray when ? [.. when.Select(item => item!.GetValue<string>())] : [];
        FieldKind kind = parameter.Kind switch
        {
            MaterialParameterKind.Texture => FieldKind.AssetId,
            MaterialParameterKind.Int => FieldKind.Int32,
            MaterialParameterKind.Uint => FieldKind.UInt32,
            MaterialParameterKind.Bool => FieldKind.Boolean,
            _ when parameter.Rows == 4 => FieldKind.Matrix4x4,
            _ => parameter.Columns switch
            {
                2 => FieldKind.Vector2,
                3 => FieldKind.Vector3,
                4 => FieldKind.Vector4,
                _ => FieldKind.Single,
            },
        };
        string[]? assetKinds = kind == FieldKind.AssetId ? [".crtexture"] : null;
        bool color = hints["Color"] is not null;
        bool limits = hints["Limits"] is not null;
        if (parameter.ArrayLength == 0)
        {
            return new SerializedField(parameter.Name, kind, min: min, max: max, tooltip: Text("Tooltip"),
                header: Text("Header"), isColor: color, label: Text("Label"), assetKinds: assetKinds,
                shownWhen: shown.Length > 0 ? shown[0] : null, shownWhenValues: shown.Length > 0 ? shown[1..] : null,
                isLimits: limits);
        }
        SerializedField element = new("", kind, min: min, max: max, isColor: color, assetKinds: assetKinds, isLimits: limits);
        return new SerializedField(parameter.Name, FieldKind.FixedArray, element, tooltip: Text("Tooltip"),
            header: Text("Header"), label: Text("Label"), fixedLength: (int)parameter.ArrayLength,
            shownWhen: shown.Length > 0 ? shown[0] : null, shownWhenValues: shown.Length > 0 ? shown[1..] : null);
    }

    // A parameter's default, from the shader's initializers, as the file
    // would hold it: a number, an array for a vector or matrix (row by
    // row), an array of those for an array; null for a texture.
    internal static JsonNode? DefaultOf(MaterialTypes.Type type, MaterialTypes.Parameter parameter)
    {
        if (parameter.Kind == MaterialParameterKind.Texture)
        {
            return parameter.ArrayLength > 0 ? new JsonArray([.. Enumerable.Repeat<JsonNode?>(null, (int)parameter.ArrayLength)]) : null;
        }
        uint components = parameter.Rows * parameter.Columns;
        JsonNode Element(uint e)
        {
            JsonNode Number(uint c)
            {
                ReadOnlySpan<byte> at = type.Defaults.AsSpan((int)(parameter.Offset + e * parameter.ArrayStride + c * 4), 4);
                return parameter.Kind switch
                {
                    MaterialParameterKind.Int => JsonValue.Create(BitConverter.ToInt32(at)),
                    MaterialParameterKind.Uint => JsonValue.Create(BitConverter.ToUInt32(at)),
                    MaterialParameterKind.Bool => JsonValue.Create(BitConverter.ToUInt32(at) != 0),
                    _ => JsonValue.Create(BitConverter.ToSingle(at)),
                };
            }
            return components == 1 ? Number(0) : new JsonArray([.. Enumerable.Range(0, (int)components).Select(c => Number((uint)c))]);
        }
        return parameter.ArrayLength == 0
            ? Element(0)
            : new JsonArray([.. Enumerable.Range(0, (int)parameter.ArrayLength).Select(e => (JsonNode?)Element((uint)e))]);
    }

    // ---------------------------------------------------------------------
    // Live edits (ADR 0170)
    // ---------------------------------------------------------------------

    // The loaded material changed as a number is dragged: its parameters as
    // drawn (texture slots in place), the one parameter changed, set back.
    private void Preview(MaterialTypes.Parameter parameter, JsonNode? value)
    {
        if (_type is not { } type || value is null || parameter.Kind == MaterialParameterKind.Texture ||
            !Acquire() || global::Crucible.Render.Api.MaterialShader(_loaded) != ShaderId ||
            global::Crucible.Render.Api.MaterialTypeName(_loaded) != type.Name)
        {
            return;
        }
        byte[] parameters = new byte[type.Size];
        if (global::Crucible.Render.Api.MaterialParameters(_loaded, parameters) != type.Size)
        {
            return;
        }
        try
        {
            using JsonDocument parsed = JsonDocument.Parse(value.ToJsonString());
            MaterialImporter.WriteValue(parameters, parameter, parsed.RootElement);
            global::Crucible.Render.Api.SetMaterialParameters(_loaded, parameters);
        }
        catch (Exception exception) when (exception is InvalidDataException or CrucibleException or FormatException)
        {
            // Not a value it takes yet (a field half typed): the file's import will say.
        }
    }

    private bool Acquire()
    {
        if (!_acquired)
        {
            try
            {
                _loaded = RenderAssets.AcquireMaterial(_asset.Id);
                _acquired = true;
            }
            catch (CrucibleException)
            {
                return false; // no renderer, or it doesn't load: no live preview
            }
        }
        return true;
    }

    private void Release()
    {
        if (_acquired)
        {
            _acquired = false;
            RenderAssets.ReleaseMaterial(_loaded);
        }
    }

    // ---------------------------------------------------------------------
    // The two kinds of field
    // ---------------------------------------------------------------------

    // Shader, Type, then AlphaMode, AlphaCutoff, DoubleSided, MaxOffset, or a sprite
    // material's BlendMode: top-level keys.
    private sealed class SettingsOwner(MaterialSection section) : IFieldOwner
    {
        public JsonNode? Shown(string name) => section._document[name]?.DeepClone() ?? name switch
        {
            "AlphaMode" => JsonValue.Create("Opaque"),
            "AlphaCutoff" => JsonValue.Create(0.5f),
            "DoubleSided" => JsonValue.Create(false),
            "MaxOffset" => JsonValue.Create(MaterialImporter.DefaultMaxOffset),
            "BlendMode" => JsonValue.Create("Alpha"),
            _ => null,
        };

        Shell IFieldOwner.Shell => section.Shell;

        Entity IFieldOwner.Entity => Entity.Null;

        bool IFieldOwner.IsSeveral => false;

        JsonNode? IFieldOwner.ValueAt(IReadOnlyList<object> path) =>
            path.Count > 0 && path[0] is string name ? ComponentSection.Json.Get(Shown(name), [.. path.Skip(1)]) : null;

        void IFieldOwner.Edit(IReadOnlyList<object> path, JsonNode? value, string title)
        {
            if (path.Count != 1 || path[0] is not string name || JsonNode.DeepEquals(value, Shown(name)))
            {
                return;
            }
            AssetId shader = section.ShaderId;
            section._document[name] = value?.DeepClone();
            if (name == "Shader")
            {
                section.Retyped(section.ShaderId, section.TypeName);
            }
            else if (name == "Type")
            {
                section.Retyped(shader, section.TypeName);
            }
            section.Edited(title);
            section.Update();
        }

        void IFieldOwner.EditEach(IReadOnlyList<object> path, Func<JsonNode?, JsonNode?> change, string title) =>
            ((IFieldOwner)this).Edit(path, change(((IFieldOwner)this).ValueAt(path)), title);

        void IFieldOwner.Revert(string field)
        {
            if (field is not ("Shader" or "Type") && section._document.Remove(field))
            {
                section.Edited("Revert " + InspectorPanel.Pretty(field));
                section.Update();
            }
        }

        void IFieldOwner.BeginGroup(string title) => section.BeginGroup();

        void IFieldOwner.EndGroup() => section.EndGroup();
    }

    // The type's parameters by name: numbers under Values, textures under
    // Textures; one left out shows the shader's default.
    private sealed class ParametersOwner(MaterialSection section) : IFieldOwner
    {
        private MaterialTypes.Parameter? Find(string name) => section._type?.Parameters.FirstOrDefault(each => each.Name == name);

        private static string PartOf(MaterialTypes.Parameter parameter) =>
            parameter.Kind == MaterialParameterKind.Texture ? "Textures" : "Values";

        public bool IsSet(string name) =>
            Find(name) is { } parameter && section._document[PartOf(parameter)] is JsonObject part && part.ContainsKey(name);

        public JsonNode? Shown(string name)
        {
            if (Find(name) is not { } parameter || section._type is not { } type)
            {
                return null;
            }
            if (section._document[PartOf(parameter)] is not JsonObject part || !part.TryGetPropertyValue(name, out JsonNode? held))
            {
                return DefaultOf(type, parameter);
            }
            // A bool that was a number when the file was saved.
            return parameter.Kind == MaterialParameterKind.Bool && held is JsonValue old && old.TryGetValue(out double number)
                ? JsonValue.Create(number != 0)
                : held?.DeepClone();
        }

        Shell IFieldOwner.Shell => section.Shell;

        Entity IFieldOwner.Entity => Entity.Null;

        bool IFieldOwner.IsSeveral => false;

        JsonNode? IFieldOwner.ValueAt(IReadOnlyList<object> path) =>
            path.Count > 0 && path[0] is string name ? ComponentSection.Json.Get(Shown(name), [.. path.Skip(1)]) : null;

        void IFieldOwner.Edit(IReadOnlyList<object> path, JsonNode? value, string title)
        {
            if (path.Count == 0 || path[0] is not string name || Find(name) is not { } parameter)
            {
                return;
            }
            // The whole parameter as it will be: an array's one element set in it.
            JsonNode? whole = value?.DeepClone();
            if (path.Count > 1)
            {
                JsonObject holder = new() { [name] = Shown(name) };
                if (!ComponentSection.Json.Set(holder, path, value))
                {
                    return;
                }
                whole = holder[name]?.DeepClone();
            }
            if (JsonNode.DeepEquals(whole, Shown(name)))
            {
                return;
            }
            string part = PartOf(parameter);
            if (section._document[part] is not JsonObject values)
            {
                values = [];
                section._document[part] = values;
            }
            values[name] = whole;
            if (section._groups > 0)
            {
                section.Preview(parameter, whole);
            }
            section.Edited(title);
            section.Update();
        }

        void IFieldOwner.EditEach(IReadOnlyList<object> path, Func<JsonNode?, JsonNode?> change, string title) =>
            ((IFieldOwner)this).Edit(path, change(((IFieldOwner)this).ValueAt(path)), title);

        void IFieldOwner.Revert(string field)
        {
            if (Find(field) is { } parameter && section._document[PartOf(parameter)] is JsonObject values &&
                values.Remove(field))
            {
                section.Edited("Revert " + InspectorPanel.Pretty(field));
                section.Update();
            }
        }

        void IFieldOwner.BeginGroup(string title) => section.BeginGroup();

        void IFieldOwner.EndGroup() => section.EndGroup();
    }
}
