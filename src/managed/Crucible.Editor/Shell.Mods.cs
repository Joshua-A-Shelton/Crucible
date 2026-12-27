using Crucible.Assets;
using Crucible.Mods;
using Crucible.Scenes;
using Crucible.Serialization;
using Crucible.UI;

namespace Crucible.Editor;

// Making mods (ADR 0144): Build > Build Mod Kit, what a game gives its
// modders; File > New Mod Project…, a project made with one, the game's
// assets read-only under Game: and its code as compiled plugins; a game's
// asset replaced in the mod; and Build > Build Mod, the mod's folder for
// players' Mods/.
internal sealed partial class Shell
{
    // The file dialogs' questions in turn: the kit, then where the project goes.
    private bool _choosingModKit;
    private string? _newModKit;
    private AssetId _replacing;

    private void RegisterModCommands()
    {
        Commands.Add(new Command("Build.ModKit", "Build Mod Kit", () => BuildModKit(), () => Project is { IsMod: false }));
        Commands.Add(new Command("Build.Mod", "Build Mod", () => BuildMod(), () => Project is { IsMod: true }));
        Commands.Add(new Command("File.NewModProject", "New Mod Project…", () =>
        {
            _choosingModKit = true;
            Platform.Api.ShowOpenFileDialog(Main.Window, "Crucible mod kits", "json");
        }));
    }

    // A file dialog's answer to one of the questions above; false if it wasn't one.
    private bool ModDialogAnswered(string? answer)
    {
        if (_choosingModKit)
        {
            _choosingModKit = false;
            if (answer is not null)
            {
                // Then where: beside the kit's folder, by default.
                _newModKit = Path.GetDirectoryName(answer);
                string start = Path.Combine(Path.GetDirectoryName(_newModKit!) ?? "", "MyMod" + Project.Extension);
                Platform.Api.ShowSaveFileDialog(Main.Window, "Crucible projects", "crproject", start);
            }
            return true;
        }
        if (_newModKit is { } kit)
        {
            _newModKit = null;
            if (answer is not null)
            {
                NewModProject(kit, answer);
            }
            return true;
        }
        if (!_replacing.IsNone)
        {
            AssetId replacing = _replacing;
            _replacing = AssetId.None;
            if (answer is not null)
            {
                ReplaceInMod(replacing, answer);
            }
            return true;
        }
        return false;
    }

    /// <summary>
    /// File &gt; New Mod Project… (ADR 0144): a mod project made with the kit
    /// in <paramref name="kitFolder"/>, named after <paramref name="projectFile"/>
    /// (its folder too, unless the file's is named so already), and opened.
    /// Returns its project file; null if it can't, with why in the Log.
    /// </summary>
    public string? NewModProject(string kitFolder, string projectFile)
    {
        string name = Path.GetFileNameWithoutExtension(projectFile);
        string folder = Path.GetDirectoryName(Path.GetFullPath(projectFile))!;
        if (!string.Equals(Path.GetFileName(folder), name, StringComparison.Ordinal))
        {
            folder = Path.Combine(folder, name);
        }
        string file = Path.Combine(folder, name + Project.Extension);
        string? problem = null;
        ModKit? kit = null;
        try
        {
            kit = ModKit.Read(kitFolder);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException
                                              or System.Text.Json.JsonException)
        {
            problem = $"{kitFolder} isn't a mod kit: {exception.Message}";
        }
        if (problem is null && !ProjectPlugins.IsName(name))
        {
            problem = $"\"{name}\" can't be a mod's name: it names its code too, so use letters, digits, and _, not starting with a digit";
        }
        if (problem is null && kit is not null && (string.Equals(name, kit.File.Game, StringComparison.OrdinalIgnoreCase) ||
                                                   Directory.Exists(Path.Combine(kit.AssembliesFolder, name))))
        {
            problem = $"\"{name}\" is the game's, or one of its plugins': name the mod something else";
        }
        if (problem is null && File.Exists(file))
        {
            problem = $"{file} is there already";
        }
        if (problem is not null)
        {
            LogError($"Can't make the mod project: {problem}");
            return null;
        }
        try
        {
            Project.CreateMod(folder, name, kitFolder);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            LogError($"Can't make the mod project: {exception.Message}");
            return null;
        }
        Log($"Made the mod project {name}, for {kit!.File.Game} {kit.File.GameVersion}, in {folder}");
        OpenProjectImportedFirst(file, () => { });
        return file;
    }

    /// <summary>
    /// The asset menu's Replace in Mod (ADR 0144): the mod's own copy of a
    /// game's asset, which replaces it once the mod is built. A scene or
    /// prefab is copied; another kind is replaced by <paramref name="source"/>,
    /// asked for if it isn't given. Returns the new asset's path; null if it
    /// can't (or is asking), with why in the Log.
    /// </summary>
    public string? ReplaceInMod(AssetId id, string? source = null)
    {
        if (Database is not { } database || database.Find(id) is not { IsGames: true, Parent.IsNone: true } game)
        {
            return null;
        }
        if (source is null && database.KindOf(id) is not (Scene.Extension or Prefab.Extension))
        {
            _replacing = id;
            Platform.Api.ShowOpenFileDialog(Main.Window, $"What imports as {database.KindOf(id)}",
                string.Join(";", database.SourceExtensionsOf(database.KindOf(id))));
            return null;
        }
        string path;
        try
        {
            path = database.ReplaceGameAsset(id, source);
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
        {
            LogError($"Can't replace {game.Path}: {exception.Message}");
            return null;
        }
        Log($"{path} replaces {game.Path} in the mod");
        RefreshAssets();
        return path;
    }

    /// <summary>
    /// Build &gt; Build Mod Kit (ADR 0144): what modders need of the game, into
    /// <paramref name="folder"/> (Build/ModKit by default): its code as the
    /// editor builds it, each assembly a compiled plugin in Assemblies/; its
    /// assets cooked into Game.crpak, with Catalog.json; and ModKit.json.
    /// Returns the folder; null if it can't, with why in the Log. A game that
    /// doesn't take mods has no kit.
    /// </summary>
    public string? BuildModKit(string? folder = null)
    {
        if (Project is not { } project || Database is not { } database || _builder is not { } builder)
        {
            Log("Can't build a mod kit: no project is open.");
            return null;
        }
        if (project.IsMod)
        {
            LogError("Can't build a mod kit: this is a mod project; a kit is built from its game's");
            return null;
        }
        if (!project.Build.AllowMods)
        {
            LogError("Can't build a mod kit: the game doesn't take players' mods. Turn on Take players' mods in Build Settings first");
            return null;
        }
        folder = Path.GetFullPath(folder ?? Path.Combine(project.Root, "Build", "ModKit"));
        Log($"Building {project.Name}'s mod kit into {folder}…");
        string staging = folder + ".building";
        DeleteFolder(staging);

        // The game's code, as the editor's build makes it: what a mod's
        // references and a mod project's Play runs.
        GameBuild? code = null;
        if (builder.HasCode)
        {
            code = builder.BuildNow();
            if (!code.Succeeded)
            {
                foreach (BuildError error in code.Errors)
                {
                    LogError($"Can't build a mod kit: {Relative(error)}");
                }
                return null;
            }
        }
        RefreshAssets();
        CookResult cooked = new Cooker(database).CookModKit(staging);
        if (!cooked.Succeeded)
        {
            foreach (string error in cooked.Errors)
            {
                LogError($"Can't build a mod kit: {error}");
            }
            DeleteFolder(staging);
            return null;
        }
        try
        {
            string assemblies = Path.Combine(staging, ModKit.AssembliesFolderName);
            if (code is { Assembly: { } game })
            {
                // The game's assembly, using every plugin with code as it does.
                KitPlugin(assemblies, builder.AssemblyName, project.Build.Version, game, code.EditorAssembly,
                    [.. project.Plugins.Where(plugin => plugin.HasCode).Select(plugin => plugin.Name)]);
                foreach (Plugin plugin in project.Plugins.Where(plugin => plugin.HasCode && !plugin.IsOfficial))
                {
                    (string runtime, string? editor) = plugin.IsCompiled
                        ? (plugin.Assembly, plugin.HasEditorAssembly ? plugin.EditorAssembly : null)
                        : (builder.PluginOutputPath(plugin),
                            GameBuilder.HasPluginEditorCode(plugin) ? builder.PluginEditorOutputPath(plugin) : null);
                    KitPlugin(assemblies, plugin.Name, plugin.Manifest.Version, runtime, editor, [.. plugin.Manifest.Uses]);
                }
            }
            File.WriteAllBytes(Path.Combine(staging, ModKit.FileName), Json.Serialize(new ModKitFile
            {
                Game = builder.AssemblyName,
                GameVersion = project.Build.Version,
                Crucible = CrucibleVersion.Text,
                TakesCode = project.Build.Runtime == PackageRuntime.Jit,
                Official = [.. project.Official],
            }));
            DeleteFolder(folder);
            Directory.Move(staging, folder);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogError($"Can't build a mod kit: {exception.Message}");
            DeleteFolder(staging);
            return null;
        }
        if (Directory.Exists(project.NativeFolder) || project.Plugins.Any(plugin => plugin.HasNative))
        {
            LogWarning("The game's C++ isn't in the mod kit: its code that calls into it can't run in a mod project's Play");
        }
        Log($"Built {project.Name}'s mod kit: {cooked.AssetCount} assets ({cooked.Size / 1024.0 / 1024.0:0.0} MiB) and " +
            $"{(code is null ? "no code" : "its code")}, into {folder}");
        return folder;
    }

    // One of the game's assemblies in a kit, as a compiled plugin: its folder,
    // its manifest stamped with this Crucible, the assembly, and its editor's.
    private static void KitPlugin(string assemblies, string name, string version, string runtime, string? editor, List<string> uses)
    {
        string folder = Path.Combine(assemblies, name);
        Directory.CreateDirectory(folder);
        foreach (string assembly in editor is null ? [runtime] : (string[])[runtime, editor])
        {
            File.Copy(assembly, Path.Combine(folder, Path.GetFileName(assembly)), overwrite: true);
            string symbols = Path.ChangeExtension(assembly, ".pdb");
            if (File.Exists(symbols))
            {
                File.Copy(symbols, Path.Combine(folder, Path.GetFileName(symbols)), overwrite: true);
            }
        }
        File.WriteAllBytes(Path.Combine(folder, name + Plugin.Extension), Json.Serialize(new PluginManifest
        {
            Name = name,
            Version = version,
            Uses = uses,
            Crucible = CrucibleVersion.Text,
        }));
    }

    /// <summary>
    /// Build &gt; Build Mod (ADR 0144): a mod project's mod, into
    /// <paramref name="folder"/> (Build/Mod/&lt;Name&gt; by default), ready for
    /// a player's Mods/: its manifest (&lt;Name&gt;.crmod), its code
    /// (&lt;Name&gt;.dll) if it has any, and its assets (&lt;Name&gt;.crpak) if it
    /// has any. Returns the folder; null if it can't, with why in the Log.
    /// </summary>
    public string? BuildMod(string? folder = null)
    {
        if (Project is not { } project || Database is not { } database || _builder is not { } builder)
        {
            Log("Can't build a mod: no project is open.");
            return null;
        }
        if (project.ModKit is not { } kit)
        {
            LogError("Can't build a mod: this isn't a mod project (File > New Mod Project…)");
            return null;
        }
        string name = builder.AssemblyName;
        folder = Path.GetFullPath(folder ?? Path.Combine(project.Root, "Build", "Mod", name));
        Log($"Building the mod {name} into {folder}…");
        List<string> errors = [];
        // A mod ships its own assembly alone: a plugin of its own has nowhere to go.
        if (project.Plugins.Where(plugin => plugin.HasCode && !plugin.IsOfficial && !plugin.IsGames).Select(plugin => plugin.Name).ToList()
            is { Count: > 0 } own)
        {
            errors.Add($"a mod can't bring plugins with code of its own yet ({string.Join(", ", own)})");
        }
        bool hasCode = builder.HasOwnCode;
        if (hasCode && !kit.File.TakesCode)
        {
            errors.Add($"{kit.File.Game} is compiled ahead (NativeAOT), so its mods can't have code; this one has some in Code/");
        }
        if (ReleaseRecord.ParseVersion(project.Build.Version) is null)
        {
            errors.Add($"the mod's version, \"{project.Build.Version}\", isn't major.minor.patch (1.0.0)");
        }
        string staging = folder + ".building";
        DeleteFolder(staging);
        Directory.CreateDirectory(staging);
        if (errors.Count == 0 && hasCode)
        {
            GameBuild built = builder.BuildMod();
            if (built.Succeeded)
            {
                File.Copy(built.Assembly!, Path.Combine(staging, name + ".dll"));
            }
            else
            {
                errors.AddRange(built.Errors.Select(Relative));
            }
        }
        CookResult? cooked = null;
        if (errors.Count == 0)
        {
            RefreshAssets();
            cooked = new Cooker(database).CookMod(staging, name);
            errors.AddRange(cooked.Errors);
            if (cooked.Succeeded && cooked.AssetCount == 0 && !hasCode)
            {
                errors.Add("the mod has nothing in it: no assets in Assets/, no code in Code/");
            }
        }
        if (errors.Count > 0)
        {
            foreach (string error in errors)
            {
                LogError($"Can't build the mod: {error}");
            }
            DeleteFolder(staging);
            return null;
        }
        try
        {
            File.WriteAllBytes(Path.Combine(staging, name + ModLoader.ManifestExtension), Json.Serialize(new ModManifest
            {
                Name = name,
                Version = project.Build.Version,
                Game = kit.File.Game,
                GameVersion = kit.File.GameVersion,
                Crucible = CrucibleVersion.Text,
                HasCode = hasCode,
            }));
            DeleteFolder(folder);
            Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
            Directory.Move(staging, folder);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogError($"Can't build the mod: {exception.Message}");
            DeleteFolder(staging);
            return null;
        }
        Log($"Built the mod {name}: {cooked!.AssetCount} assets{(hasCode ? " and its code" : "")}, for {kit.File.Game} " +
            $"{kit.File.GameVersion}, into {folder}");
        return folder;
    }

    private static void DeleteFolder(string folder)
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
