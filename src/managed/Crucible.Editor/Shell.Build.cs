using Crucible.Assets;
using Crucible.UI;

namespace Crucible.Editor;

// Building a package (ADR 0098, 0100): the Build menu's Build Settings window
// and Build, which builds the project's code, cooks what the build settings'
// scenes and include list need into Game.crpak, and packages them with the
// launcher and the .NET runtime into Build/<Platform>; headless, the editor's
// --build <folder>.
internal sealed partial class Shell
{
    private void RegisterBuildCommands()
    {
        Commands.Add(new Command("Build.Settings", "Build Settings…", ShowBuildSettings, () => Project is not null));
        Commands.Add(new Command("Build.Build", "Build", () => Build(), () => Project is { IsMod: false }));
        Commands.Add(new Command("Build.MarkRelease", "Mark as Release", () => MarkRelease(), () => Project is { IsMod: false }));
    }

    /// <summary>
    /// Build &gt; Mark as Release (ADR 0143): the last full build's Game.crpak
    /// kept as it shipped in the project's Releases/&lt;version&gt;/ with its
    /// record, for updates to patch. Returns the folder; null if it can't,
    /// with why in the Log.
    /// </summary>
    internal string? MarkRelease(string? dataFolder = null)
    {
        if (Project is not { } project)
        {
            Log("Can't mark a release: no project is open.");
            return null;
        }
        (string? folder, string? error) = ReleaseRecord.Mark(project, dataFolder);
        if (folder is null)
        {
            LogError($"Can't mark a release: {error}");
            return null;
        }
        Log($"Kept release {Path.GetFileName(folder)} in {folder}: updates set Patch From to it");
        if (_open.GetValueOrDefault("BuildSettings") is BuildSettingsPanel panel)
        {
            panel.Refresh();
        }
        return folder;
    }

    private void ShowBuildSettings()
    {
        if (!_open.ContainsKey("BuildSettings"))
        {
            TogglePanel("BuildSettings");
        }
        else if (_open["BuildSettings"] is BuildSettingsPanel panel)
        {
            // Open already, perhaps behind another tab: brought to the front.
            panel.Group?.Activate(panel);
            panel.Refresh();
        }
    }

    /// <summary>The last build this session, and when it ran; the Build Settings window shows it.</summary>
    internal (PackageResult Result, DateTime At)? LastBuild { get; private set; }

    /// <summary>
    /// Builds the project's packages, waiting for them, and logs what it
    /// did; null without a project. With <paramref name="folder"/>, this
    /// machine's package alone, there; else each of the build settings'
    /// platforms (ADR 0146) into its <see cref="Project.PackageFolderFor"/>:
    /// this machine's here, the other's on the other machine. Returns this
    /// machine's result if it built one, else the other's. What a failed
    /// step would have replaced is left as it was.
    /// </summary>
    public PackageResult? Build(string? folder = null)
    {
        if (Project is not { } project || _builder is null)
        {
            Log("Can't build: no project is open.");
            return null;
        }
        if (project.IsMod)
        {
            LogError("Can't build: a mod project builds a mod (Build > Build Mod), not a game");
            return null;
        }
        if (folder is not null)
        {
            return Built(project, BuildHere(project, Path.GetFullPath(folder)), Project.ThisPlatform);
        }
        PackageResult? here = null, there = null;
        foreach (PackagePlatform platform in project.PackagePlatforms)
        {
            if (platform == Project.ThisPlatform)
            {
                here = Built(project, BuildHere(project, project.PackageFolderFor(platform)), platform);
            }
            else
            {
                // The first that failed is the one shown, else the last.
                PackageResult? remote = BuildRemote(platform);
                there = there is { Succeeded: false } ? there : remote;
            }
        }
        return here ?? there;
    }

    /// <summary>
    /// Builds the project's package for <paramref name="platform"/> on that
    /// platform's machine (ADR 0146, 0181), into <paramref name="folder"/> here (its
    /// <see cref="Project.PackageFolderFor"/> by default), waiting for it.
    /// </summary>
    internal PackageResult? BuildRemote(PackagePlatform platform, string? folder = null)
    {
        if (Project is not { } project)
        {
            Log("Can't build: no project is open.");
            return null;
        }
        folder = Path.GetFullPath(folder ?? project.PackageFolderFor(platform));
        if (Settings.RemoteMachines.GetValueOrDefault(platform) is not { } machine)
        {
            return Built(project, new PackageResult(false, folder,
                [$"the {platform.DisplayName()} package is built on a {platform.DisplayName()} machine: set it in Build Settings' {BuildSettingsPanel.RemoteCardTitle(platform)}"],
                null, 0), platform);
        }
        Log($"Building {project.Name} for {platform.DisplayName()} on {machine.Host}, into {folder}…");
        return Built(project, new RemoteBuild(machine, Log).Package(project, platform, folder), platform);
    }

    private PackageResult BuildHere(Project project, string folder)
    {
        Log($"Building {project.Name} into {folder}…");
        return new Packager(project, _builder!, _native, Cook, Log, Database)
        {
            SteamworksSdk = Settings.SteamworksSdk,
        }.Package(folder);
    }

    // A build's end: logged, kept as the last, and the window shown it.
    private PackageResult Built(Project project, PackageResult result, PackagePlatform platform)
    {
        LastBuild = (result, DateTime.Now);
        if (result.Succeeded)
        {
            Log(result.Cook is { } cook
                ? $"Built {project.Name}: {cook.AssetCount} assets, {result.Size / 1024.0 / 1024.0:0.0} MiB in all, into {result.Folder}"
                : $"Built {project.Name} for {platform.DisplayName()} on its machine: {result.Size / 1024.0 / 1024.0:0.0} MiB in all, into {result.Folder}");
        }
        else
        {
            foreach (string error in result.Errors)
            {
                Log($"Can't build: {error}");
            }
            Log($"The build failed ({result.Errors.Count} problems).");
        }
        if (_open.GetValueOrDefault("BuildSettings") is BuildSettingsPanel panel)
        {
            panel.Refresh();
        }
        return result;
    }

    /// <summary>
    /// Cooks the project into <paramref name="folder"/>, importing what
    /// changed first, and logs what it did; null without a project. Build
    /// cooks as one of its steps; the checks cook alone.
    /// </summary>
    internal CookResult? Cook(string folder)
    {
        if (Database is not { } database || Project is not { } project)
        {
            Log("Can't cook: no project is open.");
            return null;
        }
        RefreshAssets();
        CookResult result = new Cooker(database).Cook(folder);
        if (result.Succeeded)
        {
            Log($"Cooked {result.AssetCount} assets ({result.Size / 1024.0 / 1024.0:0.0} MiB) into {result.ArchivePath}");
            if (result.Patched is int patched)
            {
                Log($"An update to release {project.Build.PatchFrom}: its Game.crpak as it shipped, and {patched} assets changed or new in {GameArchives.PatchFile}");
            }
            foreach ((string name, int count) in result.Dlc)
            {
                Log($"Cooked the DLC {name}: {count} assets");
            }
        }
        else
        {
            foreach (string error in result.Errors)
            {
                Log($"Can't cook: {error}");
            }
        }
        return result;
    }
}
