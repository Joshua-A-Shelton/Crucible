using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Crucible.Assets;

/// <summary>
/// A release kept for patching (ADR 0143): the game's version, its archive's
/// build ID, and each asset's content hash (SHA-256 of the bytes the archive
/// stores), in <c>Releases/&lt;Version&gt;/Release.crrelease</c> (JSON) beside
/// the Game.crpak that shipped. A patch build compares against it and ships
/// that Game.crpak unchanged with what changed.
/// </summary>
public sealed class ReleaseRecord
{
    public const string FileName = "Release.crrelease";

    /// <summary>The game's version the release shipped as.</summary>
    public required Version Version { get; init; }

    /// <summary>Its Game.crpak's build ID, which a patch names.</summary>
    public required Guid BuildId { get; init; }

    /// <summary>Each asset's hash, lowercase hex.</summary>
    public required IReadOnlyDictionary<AssetId, string> Hashes { get; init; }

    /// <summary>The record of a game archive, read from it.</summary>
    public static ReleaseRecord Of(string archivePath)
    {
        byte[] archive = File.ReadAllBytes(archivePath);
        (ArchiveRole role, Version version, Guid buildId, _) = ArchiveWriter.ReadHeader(archive);
        if (role != ArchiveRole.Game)
        {
            throw new InvalidDataException($"{archivePath} isn't a game's own archive ({role})");
        }
        Dictionary<AssetId, string> hashes = [];
        foreach ((AssetId id, long offset, long size, _) in ArchiveWriter.ReadIndex(archive))
        {
            hashes[id] = Hash(archive.AsSpan((int)offset, (int)size));
        }
        return new ReleaseRecord { Version = version, BuildId = buildId, Hashes = hashes };
    }

    /// <summary>A stored asset's hash, as records keep them.</summary>
    public static string Hash(ReadOnlySpan<byte> stored) => Convert.ToHexStringLower(SHA256.HashData(stored));

    /// <summary>Reads a record; throws <see cref="InvalidDataException"/> if it isn't one.</summary>
    public static ReleaseRecord Read(string path)
    {
        JsonObject json = JsonNode.Parse(File.ReadAllText(path)) as JsonObject
                          ?? throw new InvalidDataException($"{path} isn't a release record");
        Dictionary<AssetId, string> hashes = [];
        foreach ((string id, JsonNode? hash) in json["Assets"] as JsonObject ?? [])
        {
            hashes[AssetId.Parse(id)] = hash?.GetValue<string>() ?? "";
        }
        return new ReleaseRecord
        {
            Version = System.Version.Parse(json["Version"]?.GetValue<string>() ?? ""),
            BuildId = Guid.Parse(json["BuildId"]?.GetValue<string>() ?? ""),
            Hashes = hashes,
        };
    }

    /// <summary>Writes the record, assets sorted, atomically.</summary>
    public void Write(string path)
    {
        JsonObject assets = [];
        foreach ((AssetId id, string hash) in Hashes.OrderBy(pair => pair.Key.ToString(), StringComparer.Ordinal))
        {
            assets[id.ToString()] = hash;
        }
        JsonObject json = new()
        {
            ["Version"] = Version.ToString(3),
            ["BuildId"] = BuildId.ToString(),
            ["Assets"] = assets,
        };
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        Files.WriteAtomically(path, System.Text.Encoding.UTF8.GetBytes(json.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true })));
    }

    /// <summary>
    /// Marks a full build as a release (Build &gt; Mark as Release…): its
    /// Game.crpak, from <paramref name="dataFolder"/> (the package's Data by
    /// default), kept as it shipped in <c>Releases/&lt;its version&gt;/</c>
    /// with its record. Returns the folder, or why not.
    /// </summary>
    public static (string? Folder, string? Error) Mark(Project project, string? dataFolder = null)
    {
        dataFolder ??= project.PackageDataFolder;
        string archive = Path.Combine(dataFolder, Cooker.ArchiveName);
        if (!File.Exists(archive))
        {
            return (null, $"there's no build to mark ({archive}): build the game first");
        }
        if (File.Exists(Path.Combine(dataFolder, GameArchives.PatchFile)))
        {
            return (null, "the last build is an update (it has a patch): clear Patch From and build the full game to mark it");
        }
        ReleaseRecord record;
        try
        {
            record = Of(archive);
        }
        catch (InvalidDataException exception)
        {
            return (null, $"the last build's archive can't be read ({exception.Message}): build the game again");
        }
        string folder = Path.Combine(project.ReleasesFolder, record.Version.ToString(3));
        if (Directory.Exists(folder))
        {
            return (null, $"release {record.Version.ToString(3)} is kept already ({folder}): set a new version in Build Settings");
        }
        Directory.CreateDirectory(folder);
        File.Copy(archive, Path.Combine(folder, Cooker.ArchiveName));
        record.Write(Path.Combine(folder, FileName));
        return (folder, null);
    }

    /// <summary>A version as build settings write it (major.minor.patch); null if it isn't one.</summary>
    public static Version? ParseVersion(string text)
    {
        string[] parts = text.Trim().Split('.');
        if (parts.Length != 3 || parts.Any(part => !int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out _)))
        {
            return null;
        }
        return new Version(int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture),
            int.Parse(parts[2], CultureInfo.InvariantCulture));
    }
}
