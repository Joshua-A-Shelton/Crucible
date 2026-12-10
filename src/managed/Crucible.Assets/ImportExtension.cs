using System.Text.Json.Nodes;
using Crucible.Binary;
using Crucible.Serialization;

namespace Crucible.Assets;

/// <summary>
/// A plugin's addition to another importer's assets (ADR 0156): its own
/// settings, kept in the asset's sidecar under <c>Extensions</c> by its
/// <see cref="Name"/>, and its own sections written into the asset the
/// importer makes (the Physics plugin's collision data, cooked from a
/// model's triangles). Found by type in a plugin's editor assembly, as
/// importers are (ADR 0138), and given to every importer writing
/// <see cref="Extends"/>. Derive from a kind's own base
/// (<see cref="MeshImportExtension{TSettings}"/>). Names are placeholders
/// (docs/naming.md).
/// </summary>
public abstract class ImportExtension
{
    /// <summary>Its key under a sidecar's <c>Extensions</c>, and its heading in the inspector: the plugin's name.</summary>
    public abstract string Name { get; }

    /// <summary>The kind of file it adds to, by the importers' <see cref="Importer.OutputExtension"/> (".crmesh").</summary>
    public abstract string Extends { get; }

    /// <summary>Raising it imports again the assets whose settings it has.</summary>
    public abstract int Version { get; }

    /// <summary>Its settings type's fields, for the inspector.</summary>
    public abstract IReadOnlyList<SerializedField> SettingsFields { get; }

    // Canonical settings, as JSON bytes, from what a sidecar holds.
    internal abstract byte[] Canonical(JsonNode? settings);

    // Its settings when a sidecar has none, as JSON bytes.
    internal abstract byte[] Defaults();
}

/// <summary>An import extension whose settings are a <see cref="SerializedAttribute"/> type.</summary>
public abstract class ImportExtension<TSettings> : ImportExtension where TSettings : IJsonSerialized<TSettings>, new()
{
    public override IReadOnlyList<SerializedField> SettingsFields => TSettings.SerializedFields;

    internal override byte[] Canonical(JsonNode? settings) => Json.Serialize(Parse(settings));

    internal override byte[] Defaults() => Json.Serialize(new TSettings());

    internal static TSettings Parse(JsonNode? settings) =>
        settings is JsonObject found ? Json.Deserialize<TSettings>(found.ToJsonString()) : new TSettings();
}

/// <summary>
/// A model's meshes as the importer built them, for a
/// <see cref="MeshImportExtension{TSettings}"/>: each mesh's positions and
/// its first level of detail's indices, in Crucible's space.
/// </summary>
public sealed class MeshImportInput
{
    internal MeshImportInput(IReadOnlyList<MeshTriangles> meshes) => Meshes = meshes;

    /// <summary>Every mesh of the model, in the order the asset holds them.</summary>
    public IReadOnlyList<MeshTriangles> Meshes { get; }
}

/// <summary>One mesh's positions and its first level's triangle indices (every submesh's).</summary>
public sealed record MeshTriangles(System.Numerics.Vector3[] Positions, uint[] Indices);

/// <summary>
/// An import extension for models (ADR 0156): runs as a .crmesh is written,
/// with the meshes' triangles, and adds its sections to it.
/// </summary>
public abstract class MeshImportExtension<TSettings> : ImportExtension<TSettings>, IMeshImportExtension
    where TSettings : IJsonSerialized<TSettings>, new()
{
    public sealed override string Extends => ".crmesh";

    /// <summary>
    /// Adds its sections to <paramref name="output"/> (its own tags), with
    /// warnings through the context. Throwing fails the model's import.
    /// </summary>
    public abstract void Import(ImportContext context, TSettings settings, MeshImportInput input, ImportedFileWriter output);

    void IMeshImportExtension.Run(ImportContext context, JsonNode? settings, MeshImportInput input, ImportedFileWriter output) =>
        Import(context, Parse(settings), input, output);
}

// What the model importers call, whatever an extension's settings type.
internal interface IMeshImportExtension
{
    void Run(ImportContext context, JsonNode? settings, MeshImportInput input, ImportedFileWriter output);
}
