using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Serialization;

namespace Crucible.Saves;

/// <summary>
/// Marks an entity whose components a save game keeps (ADR 0142): a chest
/// opened, a door unlocked, the hero where they stood. Everything unmarked
/// comes from its scene as the game ships, so a game update's scene fixes
/// reach saves already made. Destroying a marked scene entity is saved too.
/// </summary>
[System.ComponentModel.Category("Saves"), System.ComponentModel.Description("Kept by save games: its components, or that it's gone.")]
[Crucible.Scenes.ComponentIcon("save")]
public struct Saved;

/// <summary>
/// The scene a top-level entity came from (ADR 0142): set as a scene is
/// loaded, so a save knows which scenes are open. Not saved in scenes.
/// </summary>
public struct SceneOrigin
{
    public AssetId Scene;
}

/// <summary>How a save's data is encoded; its header says, so others can be added without breaking saves.</summary>
public enum SaveEncoding
{
    /// <summary>The serializers' JSON, compressed with zstd.</summary>
    JsonZstd,
}

/// <summary>What a save says about itself (ADR 0142), read without unpacking its data: for a load menu.</summary>
[Serialized]
public sealed partial class SaveHeader
{
    /// <summary>The save file's own format: Crucible's.</summary>
    public int FormatVersion = SaveGames.FormatVersion;

    public SaveEncoding Encoding = SaveEncoding.JsonZstd;

    /// <summary>The game's save version (its <see cref="SaveMigration.Version"/>) when it was written.</summary>
    public int SaveVersion;

    /// <summary>When it was written, UTC, round-trip format ("o").</summary>
    public string SavedAt = "";

    /// <summary>Play time so far, in seconds.</summary>
    public double PlaySeconds;

    /// <summary>The game's own: what a load menu shows ("Chapter 2, Harbor").</summary>
    public string Summary = "";
}

/// <summary>A save on disk: its slot and its header.</summary>
public sealed record SaveInfo(string Slot, SaveHeader Header);

/// <summary>
/// A game's own save version, and how to bring an older whole save up to it
/// (ADR 0142): moving data between types, splitting a service. Runs before
/// anything is read; each type's own [Serialized(Version)] and Migrate still
/// run after it. Set it as <see cref="SaveGames.Migration"/>.
/// </summary>
public abstract class SaveMigration
{
    /// <summary>The version saves are written with now; 1 for a game's first.</summary>
    public abstract int Version { get; }

    /// <summary>
    /// Upgrades a save written at <paramref name="fromVersion"/>: its
    /// "Services" (by type name), "Entities" (each "Id", "Parent", and
    /// "Components" by name), "Scenes", and "Destroyed".
    /// </summary>
    public abstract void Migrate(JsonObject save, int fromVersion);
}

/// <summary>A save or a load under way (ADR 0142).</summary>
public sealed class SaveTask
{
    internal SaveTask(string slot) => Slot = slot;

    public string Slot { get; }

    /// <summary>Whether it's finished, succeeded or not.</summary>
    public bool IsDone { get; private set; }

    public bool Succeeded { get; private set; }

    /// <summary>Why it didn't succeed; empty if it did, or isn't done.</summary>
    public string Error { get; private set; } = "";

    internal void Finish(string? error)
    {
        Error = error ?? "";
        Succeeded = error is null;
        IsDone = true;
    }
}
