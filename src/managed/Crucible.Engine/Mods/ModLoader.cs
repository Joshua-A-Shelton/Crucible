using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.Loader;
using Crucible.Assets;
using Crucible.Serialization;

namespace Crucible.Mods;

/// <summary>
/// A mod's manifest (ADR 0144), <c>Mods/&lt;Name&gt;/&lt;Name&gt;.crmod</c>:
/// what it is, what it was built for, and what it needs.
/// </summary>
[Serialized]
public sealed partial class ModManifest
{
    public string Name = "";

    /// <summary>The mod's own version.</summary>
    public string Version = "1.0.0";

    /// <summary>The game it's for: the game's executable's name.</summary>
    public string Game = "";

    /// <summary>The game's version it was built against (major.minor.patch).</summary>
    public string GameVersion = "";

    /// <summary>The Crucible version it was built with.</summary>
    public string Crucible = "";

    /// <summary>Mods it needs, loaded before it.</summary>
    public List<string> Requires = [];

    /// <summary>Mods it loads after if they're there, so its assets win.</summary>
    public List<string> After = [];

    /// <summary>Whether it has code (<c>&lt;Name&gt;.dll</c>): JIT games only.</summary>
    public bool HasCode;
}

/// <summary>The player's mods in order, each on or off (ADR 0144): <c>Mods.json</c> beside <c>Mods/</c>.</summary>
[Serialized]
public sealed partial class ModList
{
    public List<ModListEntry> Mods = [];
}

[Serialized]
public sealed partial class ModListEntry
{
    public string Name = "";

    public bool Enabled = true;
}

/// <summary>One mod found (ADR 0144): its manifest, whether the player has it on, and whether it loaded, or why not.</summary>
public sealed class ModInfo
{
    internal ModInfo(string name, string folder) => (Name, Folder) = (name, folder);

    public string Name { get; }

    /// <summary>Its folder, <c>Mods/&lt;Name&gt;</c>.</summary>
    public string Folder { get; }

    /// <summary>Its manifest; null if it has none that reads.</summary>
    public ModManifest? Manifest { get; internal set; }

    /// <summary>The mod's own version, as its manifest says.</summary>
    public string Version => Manifest?.Version ?? "";

    /// <summary>The game version it was built against.</summary>
    public string GameVersion => Manifest?.GameVersion ?? "";

    /// <summary>Whether the player has it on (in Mods.json).</summary>
    public bool Enabled { get; internal set; } = true;

    /// <summary>Whether it's loaded in this run.</summary>
    public bool IsLoaded { get; internal set; }

    /// <summary>Why it didn't load, though on; empty if it did or is off.</summary>
    public string Problem { get; internal set; } = "";

    internal Archive? Archive { get; set; }

    internal Assembly? Assembly { get; set; }
}

/// <summary>
/// Players' mods (ADR 0144), for a packaged game that takes them
/// (<c>RuntimeSettings.AllowMods</c>): each a folder in the player data
/// folder's <c>Mods/</c> with its manifest, and its archive and code if it
/// has them. They load as the game starts, in the player's order
/// (<c>Mods.json</c>), each after what it needs; a later mod's assets win.
/// A mod loads if it's for this game, was built for the same major version
/// and no newer one, with this Crucible, and has what it requires; mods
/// with code need a JIT game. Changes to the list apply at the next start.
/// </summary>
public static class ModLoader
{
    /// <summary>The list's file name, beside <c>Mods/</c>.</summary>
    public const string ListFile = "Mods.json";

    /// <summary>A manifest's extension.</summary>
    public const string ManifestExtension = ".crmod";

    private static readonly List<ModInfo> _installed = [];

    /// <summary>The player's mods folder (<c>&lt;player data&gt;/&lt;Game&gt;/Mods</c>); null when mods aren't looked for.</summary>
    public static string? Folder { get; private set; }

    /// <summary>Every mod found, in load order, on or off.</summary>
    public static IReadOnlyList<ModInfo> Installed => _installed;

    /// <summary>The mods loaded in this run, in order.</summary>
    public static IReadOnlyList<ModInfo> Loaded => [.. _installed.Where(mod => mod.IsLoaded)];

    /// <summary>Turns a mod on or off for the next start; <see cref="Save"/> keeps it.</summary>
    public static void SetEnabled(string name, bool enabled)
    {
        if (_installed.Find(mod => mod.Name == name) is { } mod)
        {
            mod.Enabled = enabled;
        }
    }

    /// <summary>Moves a mod to <paramref name="index"/> in the order, for the next start; <see cref="Save"/> keeps it.</summary>
    public static void Move(string name, int index)
    {
        int at = _installed.FindIndex(mod => mod.Name == name);
        if (at < 0)
        {
            return;
        }
        ModInfo mod = _installed[at];
        _installed.RemoveAt(at);
        _installed.Insert(Math.Clamp(index, 0, _installed.Count), mod);
    }

    /// <summary>Writes the order and what's on into Mods.json.</summary>
    public static void Save()
    {
        if (Folder is null)
        {
            return;
        }
        ModList list = new() { Mods = [.. _installed.Select(mod => new ModListEntry { Name = mod.Name, Enabled = mod.Enabled })] };
        // Written beside it and moved over it, so a crash never leaves half a list.
        string path = Path.Combine(Path.GetDirectoryName(Folder)!, ListFile);
        File.WriteAllBytes(path + ".tmp", Json.Serialize(list));
        File.Move(path + ".tmp", path, overwrite: true);
    }

    /// <summary>
    /// Finds the mods in <paramref name="folder"/>, puts them in order, and
    /// loads those on that fit: their archives mounted over the game's (and
    /// its patch), their code loaded if <paramref name="jit"/>. As a
    /// packaged game starts, after its archives and before its code.
    /// </summary>
    internal static void Start(string folder, string game, Version? gameVersion, bool jit)
    {
        Close();
        Folder = folder;
        if (!Directory.Exists(folder))
        {
            return;
        }
        Find(folder);
        Order();
        Dictionary<AssetId, string> owners = [];
        foreach (ModInfo mod in _installed)
        {
            if (!mod.Enabled)
            {
                continue;
            }
            if (mod.Manifest is not { } manifest)
            {
                Diagnostics.Log.Warning($"Crucible.Mods: {mod.Name} isn't loaded: {mod.Problem}");
                continue;
            }
            mod.Problem = Refusal(mod, manifest, game, gameVersion, jit) ?? "";
            if (mod.Problem.Length == 0)
            {
                mod.Problem = Load(mod, manifest, jit) ?? "";
            }
            if (mod.Problem.Length > 0)
            {
                Diagnostics.Log.Warning($"Crucible.Mods: {mod.Name} isn't loaded: {mod.Problem}");
                continue;
            }
            mod.IsLoaded = true;
            // Two mods with one asset: the later's wins, which the player may want to know.
            foreach (AssetId id in mod.Archive?.AssetIds ?? [])
            {
                if (owners.TryGetValue(id, out string? earlier))
                {
                    Diagnostics.Log.Warning($"Crucible.Mods: {earlier} and {mod.Name} both have {id}: {mod.Name}'s is used");
                }
                owners[id] = mod.Name;
            }
            Diagnostics.Log.Info($"Crucible.Mods: loaded {mod.Name} {manifest.Version}: {mod.Archive?.Count ?? 0} assets" +
                                 (mod.Assembly is not null ? ", and code" : ""));
        }
    }

    /// <summary>The loaded mods' assemblies, in order, for the game's registrations.</summary>
    internal static IEnumerable<Assembly> Assemblies =>
        _installed.Where(mod => mod.IsLoaded && mod.Assembly is not null).Select(mod => mod.Assembly!);

    /// <summary>Unmounts the mods' archives and forgets them: for tests. Their code stays loaded.</summary>
    internal static void Close()
    {
        for (int i = _installed.Count - 1; i >= 0; --i)
        {
            if (_installed[i].Archive is { } archive)
            {
                archive.Unmount();
                archive.Dispose();
            }
        }
        _installed.Clear();
        Folder = null;
    }

    // Each folder with a manifest of its own name; the rest are ignored.
    private static void Find(string folder)
    {
        foreach (string directory in Directory.EnumerateDirectories(folder).Order(StringComparer.Ordinal))
        {
            string name = Path.GetFileName(directory);
            string manifestPath = Path.Combine(directory, name + ManifestExtension);
            if (!File.Exists(manifestPath))
            {
                continue;
            }
            ModInfo mod = new(name, directory);
            try
            {
                mod.Manifest = Json.Deserialize<ModManifest>(File.ReadAllBytes(manifestPath));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
                                                  or InvalidDataException)
            {
                mod.Problem = $"its manifest can't be read: {exception.Message}";
            }
            _installed.Add(mod);
        }
    }

    // The player's order (new mods last, by name, on), then each moved after
    // what it requires or loads after, keeping the player's order otherwise.
    private static void Order()
    {
        string listPath = Path.Combine(Path.GetDirectoryName(Folder!)!, ListFile);
        List<ModListEntry> listed = [];
        if (File.Exists(listPath))
        {
            try
            {
                listed = Json.Deserialize<ModList>(File.ReadAllBytes(listPath)).Mods;
            }
            catch (Exception exception) when (exception is IOException or System.Text.Json.JsonException or InvalidDataException)
            {
                Diagnostics.Log.Warning($"Crucible.Mods: {listPath} can't be read ({exception.Message}): every mod on, by name");
            }
        }
        List<ModInfo> byList = [];
        foreach (ModListEntry entry in listed)
        {
            if (_installed.Find(mod => mod.Name == entry.Name) is { } mod && !byList.Contains(mod))
            {
                mod.Enabled = entry.Enabled;
                byList.Add(mod);
            }
        }
        byList.AddRange(_installed.Where(mod => !byList.Contains(mod)));

        // Placed once everything before it that it names is placed; a cycle
        // leaves its mods out, with why.
        List<ModInfo> ordered = [];
        List<ModInfo> pending = [.. byList];
        while (pending.Count > 0)
        {
            ModInfo? next = pending.Find(mod => Before(mod).All(name =>
                ordered.Any(placed => placed.Name == name) || !pending.Any(waiting => waiting.Name == name)));
            if (next is null)
            {
                foreach (ModInfo mod in pending)
                {
                    mod.Problem = $"it and {string.Join(", ", pending.Where(other => other != mod).Select(other => other.Name))} each need to load after the other";
                    mod.Manifest = null;
                }
                ordered.AddRange(pending);
                break;
            }
            pending.Remove(next);
            ordered.Add(next);
        }
        _installed.Clear();
        _installed.AddRange(ordered);

        static IEnumerable<string> Before(ModInfo mod) => mod.Manifest is { } manifest ? manifest.Requires.Concat(manifest.After) : [];
    }

    // Why a mod that's on doesn't fit this game; null if it does.
    private static string? Refusal(ModInfo mod, ModManifest manifest, string game, Version? gameVersion, bool jit)
    {
        if (manifest.Name != mod.Name)
        {
            return $"its manifest names it {manifest.Name}";
        }
        if (!string.Equals(manifest.Game, game, StringComparison.Ordinal))
        {
            return $"it's a mod for {manifest.Game}, not {game}";
        }
        if (!Version.TryParse(manifest.GameVersion, out Version? builtFor))
        {
            return $"its game version, \"{manifest.GameVersion}\", isn't one";
        }
        if (gameVersion is not null && (builtFor.Major != gameVersion.Major || builtFor > gameVersion))
        {
            return builtFor > gameVersion
                ? $"it needs version {builtFor} of the game; this is {gameVersion}"
                : $"it was made for version {builtFor} of the game, and {gameVersion} may have changed what it uses: it needs updating";
        }
        if (!CrucibleVersion.Accepts(manifest.Crucible))
        {
            return $"it was built with Crucible {manifest.Crucible}; this game has {CrucibleVersion.Text}";
        }
        if (manifest.HasCode && !jit)
        {
            return "it has code, and this game is compiled ahead (NativeAOT), so it takes only mods without code";
        }
        foreach (string required in manifest.Requires)
        {
            if (_installed.Find(other => other.Name == required) is not { IsLoaded: true })
            {
                return $"it needs {required}, which isn't loaded";
            }
        }
        return null;
    }

    // Its archive mounted and its code loaded; why not if either fails.
    private static string? Load(ModInfo mod, ModManifest manifest, bool jit)
    {
        string archivePath = Path.Combine(mod.Folder, mod.Name + ".crpak");
        if (File.Exists(archivePath))
        {
            try
            {
                Archive archive = Archive.Open(archivePath);
                if (archive.Role != ArchiveRole.Mod)
                {
                    archive.Dispose();
                    return $"{mod.Name}.crpak isn't a mod's archive";
                }
                archive.Mount();
                mod.Archive = archive;
            }
            catch (CrucibleException exception)
            {
                return $"its archive can't be opened ({exception.Status})";
            }
        }
        if (manifest.HasCode && jit)
        {
            string assembly = Path.Combine(mod.Folder, mod.Name + ".dll");
            if (LoadCode(assembly) is { } loaded)
            {
                mod.Assembly = loaded;
            }
            else
            {
                mod.Archive?.Unmount();
                mod.Archive?.Dispose();
                mod.Archive = null;
                return $"its code ({assembly}) can't be loaded";
            }
        }
        return null;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Mods with code load only under a JIT (checked by the caller).")]
    private static Assembly? LoadCode(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }
        EnsureResolving();
        try
        {
            return AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
        }
        catch (Exception exception) when (exception is BadImageFormatException or FileLoadException or IOException)
        {
            Diagnostics.Log.Warning($"Crucible.Mods: {path}: {exception.Message}");
            return null;
        }
    }

    // A mod's code referencing another mod's (one it requires) finds it in its folder.
    private static bool _resolving;

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Mods with code load only under a JIT.")]
    private static void EnsureResolving()
    {
        if (_resolving)
        {
            return;
        }
        _resolving = true;
        AssemblyLoadContext.Default.Resolving += (context, name) =>
            _installed.Find(mod => mod.Name == name.Name && mod.Manifest?.HasCode == true) is { } mod &&
            File.Exists(Path.Combine(mod.Folder, mod.Name + ".dll"))
                ? context.LoadFromAssemblyPath(Path.Combine(mod.Folder, mod.Name + ".dll"))
                : null;
    }
}
