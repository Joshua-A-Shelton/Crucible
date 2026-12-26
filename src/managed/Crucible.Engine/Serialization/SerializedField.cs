namespace Crucible.Serialization;

/// <summary>What a serialized member holds (ADR 0069): how its JSON looks and which editor shows it.</summary>
public enum FieldKind
{
    Boolean,
    Byte,
    SByte,
    Int16,
    UInt16,
    Int32,
    UInt32,
    Int64,
    UInt64,
    Single,
    Double,
    String,
    Guid,
    AssetId,
    Entity,
    Vector2,
    Vector3,
    Vector4,
    Quaternion,
    Matrix4x4,
    Enum,
    Nullable,
    Array,
    List,
    Dictionary,
    Serialized,

    /// <summary>An inline array of a set length (a C++ array's mirror, ADR 0093): saved as a JSON array, never resized.</summary>
    FixedArray,
}

/// <summary>
/// One member of a <see cref="SerializedAttribute"/> type as its JSON
/// shows it (ADR 0069), from the type's generated <c>SerializedFields</c>:
/// its name (the JSON key), its kind, and the editor hints on it. An editor
/// reads a value's JSON, changes one member, and writes it back, so nothing
/// here touches the value itself.
/// </summary>
public sealed class SerializedField
{
    private readonly Func<IReadOnlyList<SerializedField>>? _fields;
    private readonly bool _limits;

    /// <summary>For generated code: <paramref name="fields"/> gives a nested type's table, read when first asked for.</summary>
    public SerializedField(string name, FieldKind kind, SerializedField? element = null, string[]? enumNames = null,
        Func<IReadOnlyList<SerializedField>>? fields = null, float min = float.NaN, float max = float.NaN,
        string? tooltip = null, string? header = null, bool isColor = false, bool isLayers = false,
        string? label = null, string[]? assetKinds = null, bool needsSkeleton = false,
        string[]? entityComponents = null, string? meshOf = null, int fixedLength = 0, bool isBoneName = false,
        bool isAnimationWindowName = false, bool isSortingLayer = false, string? drawer = null, string? shownWhen = null,
        string[]? shownWhenValues = null, bool isLimits = false, bool isYawPitchRoll = false,
        MaterialUse? materialFor = null, string? section = null)
    {
        Name = name;
        Kind = kind;
        Element = element;
        EnumNames = enumNames ?? [];
        _fields = fields;
        Min = min;
        Max = max;
        Tooltip = tooltip;
        Header = header;
        Section = section;
        IsColor = isColor;
        IsLayers = isLayers;
        Label = label;
        // A skinned model is a model, and a material for something a material, whatever else it names.
        AssetKinds = assetKinds ?? (needsSkeleton ? [".crmesh"] : materialFor is not null ? [".crmat"] : []);
        MaterialFor = materialFor;
        NeedsSkeleton = needsSkeleton;
        EntityComponents = entityComponents ?? [];
        MeshOf = meshOf;
        FixedLength = fixedLength;
        IsBoneName = isBoneName;
        IsAnimationWindowName = isAnimationWindowName;
        IsSortingLayer = isSortingLayer;
        Drawer = drawer;
        ShownWhen = shownWhen;
        ShownWhenValues = shownWhenValues ?? [];
        _limits = isLimits;
        IsYawPitchRoll = isYawPitchRoll;
    }

    /// <summary>The member's name and JSON key; empty for a list's or dictionary's items.</summary>
    public string Name { get; }

    public FieldKind Kind { get; }

    /// <summary>What a nullable, array, list, or dictionary holds.</summary>
    public SerializedField? Element { get; }

    /// <summary>An enum's names, in declaration order (enums are saved by name).</summary>
    public IReadOnlyList<string> EnumNames { get; }

    /// <summary>A nested <see cref="FieldKind.Serialized"/> type's members; empty for other kinds.</summary>
    public IReadOnlyList<SerializedField> Fields => _fields?.Invoke() ?? [];

    /// <summary>From <see cref="RangeAttribute"/> or <see cref="LimitsAttribute"/>; NaN without one.</summary>
    public float Min { get; }

    public float Max { get; }

    public bool HasRange => !float.IsNaN(Min) && !float.IsNaN(Max);

    /// <summary>Whether a range is shown as a slider: from <see cref="RangeAttribute"/>, not <see cref="LimitsAttribute"/>.</summary>
    public bool ShowsSlider => HasRange && !_limits;

    /// <summary>From <see cref="YawPitchRollAttribute"/>: a rotation's angles labelled P, Y, R (pitch, yaw, roll).</summary>
    public bool IsYawPitchRoll { get; }

    /// <summary>From <see cref="TooltipAttribute"/>.</summary>
    public string? Tooltip { get; }

    /// <summary>From <see cref="HeaderAttribute"/>: a heading shown above it.</summary>
    public string? Header { get; }

    /// <summary>From <see cref="SectionAttribute"/>: the folding section it starts.</summary>
    public string? Section { get; }

    /// <summary>From <see cref="ColorAttribute"/>: a Vector3 (RGB) or Vector4 (RGBA) shown as a color.</summary>
    public bool IsColor { get; }

    /// <summary>From <see cref="LayersAttribute"/>: a uint shown as a layer mask.</summary>
    public bool IsLayers { get; }

    /// <summary>From <see cref="LabelAttribute"/>: the name the inspector shows, or null for its own.</summary>
    public string? Label { get; }

    /// <summary>From <see cref="AssetKindAttribute"/>: the imported extensions an asset field accepts; empty for any.</summary>
    public IReadOnlyList<string> AssetKinds { get; }

    /// <summary>From <see cref="MaterialForAttribute"/>: what its material is used for; null for any asset.</summary>
    public MaterialUse? MaterialFor { get; }

    /// <summary>From <see cref="SkinnedAttribute"/>: only models with a skeleton.</summary>
    public bool NeedsSkeleton { get; }

    /// <summary>From <see cref="EntityWithAttribute"/>: the components (full type names) an entity field's entity needs.</summary>
    public IReadOnlyList<string> EntityComponents { get; }

    /// <summary>From <see cref="MeshOfAttribute"/>: the field holding the model this mesh index is of.</summary>
    public string? MeshOf { get; }

    /// <summary>A <see cref="FieldKind.FixedArray"/>'s length; 0 for other kinds.</summary>
    public int FixedLength { get; }

    /// <summary>From <see cref="BoneNameAttribute"/>: a uint picked as a bone's name.</summary>
    public bool IsBoneName { get; }

    /// <summary>From <see cref="AnimationWindowNameAttribute"/>: a uint picked as an animation window's name.</summary>
    public bool IsAnimationWindowName { get; }

    /// <summary>From <see cref="SortingLayerAttribute"/>: a uint picked as a sorting layer, by name (ADR 0104).</summary>
    public bool IsSortingLayer { get; }

    /// <summary>From <see cref="DrawerAttribute"/> (ADR 0126): the drawer the Inspector uses for it, by name; null for the generated editor.</summary>
    public string? Drawer { get; }

    /// <summary>From <see cref="ShownWhenAttribute"/> (ADR 0157): the member deciding whether it's shown; null for always.</summary>
    public string? ShownWhen { get; }

    /// <summary>The values of <see cref="ShownWhen"/> showing it, as saved (an enum's names, "true", "false", numbers).</summary>
    public IReadOnlyList<string> ShownWhenValues { get; }

    /// <summary>Whether it's shown, given the value its <see cref="ShownWhen"/> member holds.</summary>
    public bool ShownFor(System.Text.Json.Nodes.JsonNode? value)
    {
        if (ShownWhen is null)
        {
            return true;
        }
        string saved = value is System.Text.Json.Nodes.JsonValue plain && plain.TryGetValue(out string? text)
            ? text
            : value?.ToJsonString() ?? "";
        return ShownWhenValues.Contains(saved, StringComparer.Ordinal);
    }
}
