namespace Crucible.Serialization;

/// <summary>
/// Opts a type into source-generated serialization (ADR 0021, 0038): its
/// public fields and public get/set properties are saved, in declaration
/// order. On a non-public member of such a type, saves that member too.
/// Names are placeholders (docs/naming.md).
/// </summary>
/// <remarks>
/// The type must be <c>partial</c> (the generator adds its reader and
/// writer to it), with a parameterless constructor. The generator reports
/// anything it can't save as a compile error.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Field | AttributeTargets.Property,
    Inherited = false)]
public sealed class SerializedAttribute : Attribute
{
    /// <summary>
    /// The type's data version, 1 by default. Above 1, the type declares
    /// <c>static void Migrate(JsonObject data, int fromVersion)</c>, which
    /// upgrades older data before it is read.
    /// </summary>
    public int Version { get; set; } = 1;
}

/// <summary>Leaves a public member out of a <see cref="SerializedAttribute"/> type's data.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
public sealed class NotSerializedAttribute : Attribute;

/// <summary>
/// A member's earlier name: data saved under it is still read, and is
/// written under the new name from then on (ADR 0021). On an enum's value,
/// or a component type (its full name, ADR 0138), likewise.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property | AttributeTargets.Struct | AttributeTargets.Class,
    AllowMultiple = true, Inherited = false)]
public sealed class FormerlyNamedAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

/// <summary>
/// Editor hint (ADR 0069): a number is kept between <paramref name="min"/> and
/// <paramref name="max"/> when edited in the inspector. Saved data isn't
/// checked.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
public sealed class RangeAttribute(float min, float max) : Attribute
{
    public float Min { get; } = min;

    public float Max { get; } = max;
}

/// <summary>
/// Editor hint: a number is kept between <paramref name="min"/> and
/// <paramref name="max"/> when edited in the inspector, like
/// <see cref="RangeAttribute"/>, but shown as a number alone, without a
/// slider: for bounds that only keep a value sensible (a mass, a distance)
/// rather than a span to pick from. Saved data isn't checked.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
public sealed class LimitsAttribute(float min, float max) : Attribute
{
    public float Min { get; } = min;

    public float Max { get; } = max;
}

/// <summary>
/// Editor hint: a <c>Quaternion</c>'s three angles are labelled P, Y, and R
/// (pitch, yaw, roll) in the inspector, a tooltip saying which way each
/// turns, rather than X, Y, Z. Only where those are true: a rotation in an entity's own space
/// (left-handed, Y up, Z forward), as <c>LocalTransform</c>'s is.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
public sealed class YawPitchRollAttribute : Attribute;

/// <summary>Editor hint (ADR 0069): text shown when the pointer rests on the member in the inspector.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
public sealed class TooltipAttribute(string text) : Attribute
{
    public string Text { get; } = text;
}

/// <summary>
/// Editor hint (ADR 0089): an asset field (or a list of them) accepts only
/// these kinds, by their imported files' extensions (".crmesh", ".crclip",
/// ".crprefab"); its picker lists only them.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
public sealed class AssetKindAttribute(params string[] extensions) : Attribute
{
    public IReadOnlyList<string> Extensions { get; } = extensions;
}

/// <summary>What a material is used for: what <see cref="MaterialForAttribute"/> asks of one.</summary>
public enum MaterialUse
{
    /// <summary>A 3D material: models, and plants.</summary>
    Mesh,
    /// <summary>A sprite material (<c>ISpriteMaterial</c>): sprites, tilemaps, and 2D effects.</summary>
    Sprite,
    /// <summary>A 3D material that blends and that particles can use (<c>IParticleMaterial</c>): 3D effects and ribbons.</summary>
    Particle,
}

/// <summary>
/// Editor hint: an asset field (or a list of them) accepts only materials
/// that work for a use; its picker lists only them.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
public sealed class MaterialForAttribute(MaterialUse use) : Attribute
{
    public MaterialUse Use { get; } = use;
}

/// <summary>Editor hint (ADR 0089): an asset field accepts only models with a skeleton.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
public sealed class SkinnedAttribute : Attribute;

/// <summary>
/// Editor hint (ADR 0089): an entity field accepts only entities with these
/// components, and not its own entity; its picker lists only them.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
public sealed class EntityWithAttribute(params Type[] components) : Attribute
{
    public IReadOnlyList<Type> Components { get; } = components;
}

/// <summary>
/// Editor hint (ADR 0089): an int field is the index of a mesh of the model
/// in another field of the same type (named), picked by the mesh's name.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
public sealed class MeshOfAttribute(string field) : Attribute
{
    public string Field { get; } = field;
}

/// <summary>
/// Editor hint (ADR 0087): the name the inspector shows for the member, in
/// place of its own (which stays its JSON key).
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
public sealed class LabelAttribute(string text) : Attribute
{
    public string Text { get; } = text;
}

/// <summary>
/// Editor hint (ADR 0126): the Inspector draws the member with the drawer an
/// editor extension registered under this name (<c>editor.Inspector.AddDrawer</c>),
/// whatever its type; the generated editor without one.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
public sealed class DrawerAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

/// <summary>Editor hint (ADR 0069): a heading shown above the member, starting a group.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
public sealed class HeaderAttribute(string text) : Attribute
{
    public string Text { get; } = text;
}

/// <summary>
/// Editor hint (ADR 0189): a folding section of the component's card in the
/// Inspector, closed until it's clicked, holding the members from this one to
/// the next with a section. Those that always show come before the first.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
public sealed class SectionAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

/// <summary>
/// Editor hint (ADR 0069): a <c>Vector3</c> (RGB) or <c>Vector4</c> (RGBA) is a
/// color, shown as a swatch with a picker. Components are linear, 0 to 1
/// (above 1 for HDR).
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
public sealed class ColorAttribute : Attribute;

/// <summary>
/// Editor hint (ADR 0075): a <c>uint</c> is a layer mask, one bit per layer,
/// shown by the project's layer names (<c>PhysicsLayers</c>).
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
public sealed class LayersAttribute : Attribute;

/// <summary>
/// Editor hint (ADR 0096): a <c>uint</c> is a bone's name hash
/// (<c>AnimationEvent.NameOf</c>; 0 for none), picked by name from the
/// skeleton of the nearest Animator above the entity.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
public sealed class BoneNameAttribute : Attribute;

/// <summary>
/// Editor hint (ADR 0096): a <c>uint</c> is an animation window's name hash
/// (0 for none), picked by name from the windows on the project's clips.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
public sealed class AnimationWindowNameAttribute : Attribute;

/// <summary>
/// Editor hint (ADR 0104): a <c>uint</c> is a sorting layer's index, picked by
/// name from the project's <c>SortingLayers</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
public sealed class SortingLayerAttribute : Attribute;

/// <summary>
/// Editor hint (ADR 0157): the member is shown only while another member of
/// the same type holds one of <paramref name="values"/> (enum values, or
/// their names; bools); hidden otherwise, its value kept.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
public sealed class ShownWhenAttribute(string field, params object[] values) : Attribute
{
    public string Field { get; } = field;

    public IReadOnlyList<object> Values { get; } = values;
}
