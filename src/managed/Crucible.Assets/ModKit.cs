using System.Buffers.Binary;
using Crucible.Serialization;

namespace Crucible.Assets;

/// <summary>What a mod kit says of its game (ADR 0144): <c>ModKit.json</c>.</summary>
[Serialized]
public partial class ModKitFile
{
    /// <summary>The game's name, its executable's: what a mod's manifest names.</summary>
    public string Game = "";

    /// <summary>The game's version the kit was built from: a mod built with it needs at least that.</summary>
    public string GameVersion = "";

    /// <summary>The Crucible it was built with; a mod project needs the same line.</summary>
    public string Crucible = "";

    /// <summary>Whether the game runs on a JIT, so its mods may have code; a NativeAOT game's may not.</summary>
    public bool TakesCode;

    /// <summary>The official plugins the game uses (ADR 0123), as its project file lists them.</summary>
    public List<string> Official = [OfficialPlugins.All];
}

/// <summary>One of the game's assets in a mod kit's catalog (ADR 0144).</summary>
[Serialized]
public partial class ModCatalogEntry
{
    public AssetId Id;

    /// <summary>Its path under <c>Game:</c> ("Models/Walker.gltf"; a plugin's under Plugins/&lt;Name&gt;/); empty for a sub-asset.</summary>
    public string Path = "";

    /// <summary>Its kind, as the archive stores it (".crmesh", ".crscene").</summary>
    public string Kind = "";

    /// <summary>A sub-asset's parent, and its name among the parent's.</summary>
    public AssetId Parent;

    public string Name = "";

    /// <summary>The assets it names, as the game's cook followed them.</summary>
    public List<AssetId> References = [];
}

/// <summary>A mod kit's catalog (ADR 0144), <c>Catalog.json</c>: what each asset in its Game.crpak is.</summary>
[Serialized]
public partial class ModCatalog
{
    public List<ModCatalogEntry> Assets = [];
}

/// <summary>
/// A mod kit (ADR 0144): what a game gives its modders, from Build &gt; Build
/// Mod Kit. <c>ModKit.json</c> names the game; <c>Assemblies/</c> holds its
/// code as compiled plugins (the game's assembly and its plugins', each in a
/// folder of its own), which a mod project's code references and its Play
/// runs; <c>Game.crpak</c> holds its assets cooked, and <c>Catalog.json</c>
/// says what each is. A mod project shows them read-only under
/// <see cref="Project.GameRoot"/>, extracted into its Cache.
/// </summary>
public sealed class ModKit
{
    public const string FileName = "ModKit.json";
    public const string CatalogFileName = "Catalog.json";
    public const string AssembliesFolderName = "Assemblies";

    private ModKit(string folder, ModKitFile file)
    {
        Folder = folder;
        File = file;
    }

    /// <summary>Its folder.</summary>
    public string Folder { get; }

    public ModKitFile File { get; }

    /// <summary>The game's code, as compiled plugins.</summary>
    public string AssembliesFolder => Path.Combine(Folder, AssembliesFolderName);

    public string ArchivePath => Path.Combine(Folder, Cooker.ArchiveName);

    public string CatalogPath => Path.Combine(Folder, CatalogFileName);

    /// <summary>Reads a kit's <c>ModKit.json</c>; throws if it isn't one.</summary>
    public static ModKit Read(string folder)
    {
        string path = Path.Combine(folder, FileName);
        ModKitFile file = Json.Deserialize<ModKitFile>(System.IO.File.ReadAllBytes(path));
        if (file.Game.Length == 0)
        {
            throw new InvalidDataException($"{path} names no game");
        }
        return new ModKit(Path.GetFullPath(folder), file);
    }

    /// <summary>Its catalog; empty if it has none.</summary>
    public ModCatalog ReadCatalog() =>
        System.IO.File.Exists(CatalogPath) ? Json.Deserialize<ModCatalog>(System.IO.File.ReadAllBytes(CatalogPath)) : new ModCatalog();

    /// <summary>
    /// Extracts the archive's assets into <paramref name="folder"/>, unless
    /// what's there came from this archive already: each asset with a path at
    /// it under <c>Assets/</c> (a scene's or prefab's text, others as cooked),
    /// each sub-asset as <c>SubAssets/&lt;ID&gt;&lt;Kind&gt;</c>. Returns whether it extracted.
    /// </summary>
    public bool Extract(ModCatalog catalog, string folder)
    {
        string stampPath = Path.Combine(folder, "Kit.stamp");
        using FileStream archive = System.IO.File.OpenRead(ArchivePath);
        byte[] header = new byte[96];
        archive.ReadExactly(header);
        (_, _, Guid build, _) = ArchiveWriter.ReadHeader(header);
        string stamp = $"{build:N} {catalog.Assets.Count}";
        if (System.IO.File.Exists(stampPath) && System.IO.File.ReadAllText(stampPath) == stamp)
        {
            return false;
        }
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
        Directory.CreateDirectory(folder);
        Dictionary<AssetId, (long Offset, long Size)> index = ReadIndex(archive, header);
        foreach (ModCatalogEntry entry in catalog.Assets)
        {
            if (!index.TryGetValue(entry.Id, out (long Offset, long Size) at) || ExtractedPath(folder, entry) is not { } path)
            {
                continue;
            }
            byte[] bytes = new byte[at.Size];
            archive.Position = at.Offset;
            archive.ReadExactly(bytes);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            System.IO.File.WriteAllBytes(path, bytes);
        }
        System.IO.File.WriteAllText(stampPath, stamp);
        return true;
    }

    /// <summary>Where <see cref="Extract"/> puts an asset; null for a path that can't be a file's.</summary>
    public static string? ExtractedPath(string folder, ModCatalogEntry entry)
    {
        if (!entry.Parent.IsNone)
        {
            return Path.Combine(folder, "SubAssets", entry.Id + entry.Kind);
        }
        if (entry.Path.Length == 0 || entry.Path.Contains(AssetPaths.PluginSeparator) ||
            entry.Path.Split('/').Any(part => part is "" or "." or ".."))
        {
            return null;
        }
        return Path.Combine(folder, "Assets", entry.Path.Replace('/', Path.DirectorySeparatorChar));
    }

    // The archive's index, read without reading the assets.
    private static Dictionary<AssetId, (long, long)> ReadIndex(FileStream archive, byte[] header)
    {
        int count = (int)BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8));
        long indexOffset = (long)BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(16));
        byte[] index = new byte[count * 48];
        archive.Position = indexOffset;
        archive.ReadExactly(index);
        Dictionary<AssetId, (long, long)> entries = [];
        for (int i = 0; i < count; ++i)
        {
            ReadOnlySpan<byte> entry = index.AsSpan(i * 48, 48);
            entries[new AssetId(new Guid(entry[..16]))] = ((long)BinaryPrimitives.ReadUInt64LittleEndian(entry[16..]),
                (long)BinaryPrimitives.ReadUInt64LittleEndian(entry[24..]));
        }
        return entries;
    }

    /// <summary>
    /// A catalog path for a game's asset path: its own as it is; a plugin's
    /// ("Dialogue:Icons/Talk.png") under Plugins/&lt;Name&gt;/.
    /// </summary>
    public static string CatalogPathOf(string assetPath) =>
        AssetPaths.PluginOf(assetPath) is { } plugin
            ? $"Plugins/{plugin}/{AssetPaths.WithinRoot(assetPath)}"
            : assetPath;
}
