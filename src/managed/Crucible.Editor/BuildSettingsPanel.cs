using Crucible.Assets;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// The Build Settings window (ADR 0098, 0100): the project file's "Build"
/// section, edited, in three cards. Scenes (the first starts the game) and
/// Always Include are added from a drop-down of the project's assets or by
/// dropping them from the Assets panel; Build has the ReadyToRun checkbox,
/// where the package goes, and the last build. Release has the game's
/// version, the release an update patches, and Mark as Release; DLC has
/// each DLC's name, scenes, and Always Include (ADR 0143). Every change is
/// saved into the project file at once.
/// </summary>
public sealed class BuildSettingsPanel : EditorPanel
{
    private readonly Shell _shell;
    private readonly StackPanel _scenes = new() { Spacing = 3 };
    private readonly StackPanel _include = new() { Spacing = 3 };
    private readonly Label _where = new() { Wrap = true };
    private readonly Label _lastBuild = new() { Wrap = true };
    private readonly Toggle _readyToRun = new("Precompile (ReadyToRun)");
    // Mods (ADR 0144): whether the game takes players' mods.
    private readonly Toggle _allowMods = new("Take players' mods");
    private readonly ComboBox _runtime = new() { Options = ["JIT (allows mods)", "NativeAOT (one executable, no mods)"] };
    private readonly ComboBox _configuration = new() { Options = ["Shipping", "Development (every message)"] };
    // The game's icon (ADR 0140): Crucible's, or one of the project's images.
    private readonly ComboBox _icon = new();
    private AssetId[] _iconChoices = [];
    private readonly ComboBox _uiTheme = new();
    private AssetId[] _uiThemeChoices = [];
    // Release (ADR 0143): the version, and the release an update patches.
    private readonly TextField _version = new() { MinWidth = 120 };
    private readonly Label _versionProblem = new() { Wrap = true };
    private readonly ComboBox _patchFrom = new();
    private string[] _releases = [];
    private readonly StackPanel _dlc = new() { Spacing = 8 };
    // Steam (ADR 0145): the game's app ID, and this machine's Steamworks SDK.
    private readonly TextField _steamAppId = new() { MinWidth = 120 };
    private readonly TextField _steamSdk = new() { MinWidth = 240 };
    private readonly Label _steamStatus = new() { Wrap = true };
    private readonly UIElement _steamCard;
    // Packages for every platform (ADR 0146, 0181): which, and a machine for
    // each other one.
    private readonly Toggle _linux = new(nameof(PackagePlatform.Linux));
    private readonly Toggle _windows = new(nameof(PackagePlatform.Windows));
    private readonly Toggle _macOS = new(nameof(PackagePlatform.MacOS));
    private readonly Dictionary<PackagePlatform, RemoteCard> _remotes = [];
    // macOS's bundle identifier (ADR 0181), shown while a macOS package is built.
    private readonly TextField _bundleIdentifier = new() { MinWidth = 120 };
    private readonly Label _bundleIdentifierHint = new() { Wrap = true };
    private readonly UIElement _bundleIdentifierRow;
    private bool _refreshing;
    private Project? _shown;

    internal BuildSettingsPanel(Shell shell) : base("BuildSettings", "Build Settings")
    {
        _shell = shell;
        _where.Classes.Add("hint");
        SceneAdder = new AddPicker("Add scene…", SceneChoices);
        IncludeAdder = new AddPicker("Add asset or folder…", IncludeChoices);
        BuildButton = new Button("Build") { HorizontalAlignment = HorizontalAlignment.Start };
        BuildButton.Classes.Add("primary");
        BuildButton.Clicked += _ => _shell.Build();
        _runtime.SelectionChanged += box =>
        {
            if (!_refreshing && box.SelectedIndex >= 0)
            {
                Change(build => build.Runtime = box.SelectedIndex == 1 ? PackageRuntime.NativeAot : PackageRuntime.Jit);
            }
        };
        _configuration.SelectionChanged += box =>
        {
            if (!_refreshing && box.SelectedIndex >= 0)
            {
                Change(build => build.Configuration =
                    box.SelectedIndex == 1 ? PackageConfiguration.Development : PackageConfiguration.Shipping);
            }
        };
        _readyToRun.Changed += toggle =>
        {
            if (!_refreshing)
            {
                Change(build => build.ReadyToRun = toggle.IsOn);
            }
        };
        _allowMods.Changed += toggle =>
        {
            if (!_refreshing)
            {
                Change(build => build.AllowMods = toggle.IsOn);
            }
        };

        _icon.SelectionChanged += box =>
        {
            if (!_refreshing && box.SelectedIndex >= 0 && box.SelectedIndex < _iconChoices.Length)
            {
                AssetId icon = _iconChoices[box.SelectedIndex];
                Change(build => build.Icon = icon);
            }
        };

        // The game's UI theme (ADR 0167): in the project file, not the build
        // settings, and installed at once so Play uses it.
        _uiTheme.SelectionChanged += box =>
        {
            if (!_refreshing && box.SelectedIndex >= 0 && box.SelectedIndex < _uiThemeChoices.Length &&
                _shell.Project is { } project)
            {
                project.SetUITheme(_uiThemeChoices[box.SelectedIndex]);
                RuntimeSettings.Install(project.RuntimeSettings);
                Refresh();
            }
        };

        _versionProblem.Classes.Add("log-error");
        _version.Committed += field =>
        {
            if (_refreshing)
            {
                return;
            }
            if (ReleaseRecord.ParseVersion(field.Text) is { } version)
            {
                Change(build => build.Version = version.ToString(3));
            }
            else
            {
                _versionProblem.Text = $"\"{field.Text}\" isn't a version: major.minor.patch, like 1.2.0.";
                _versionProblem.Visibility = Visibility.Visible;
            }
        };
        _patchFrom.SelectionChanged += box =>
        {
            if (!_refreshing && box.SelectedIndex >= 0)
            {
                string release = box.SelectedIndex == 0 ? "" : _releases[box.SelectedIndex - 1];
                Change(build => build.PatchFrom = release);
            }
        };
        MarkReleaseButton = new Button("Mark as Release") { HorizontalAlignment = HorizontalAlignment.Start };
        MarkReleaseButton.Clicked += _ => _shell.MarkRelease();
        AddDlcButton = new Button("Add DLC") { HorizontalAlignment = HorizontalAlignment.Start };
        AddDlcButton.Clicked += _ => Change(build => build.Dlc.Add(new DlcBuild { Name = NewDlcName(build) }));

        _steamAppId.Committed += field =>
        {
            if (_refreshing)
            {
                return;
            }
            if (uint.TryParse(field.Text.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out uint app) ||
                field.Text.Trim().Length == 0)
            {
                Change(build => build.SteamAppId = app);
            }
            else
            {
                _steamStatus.Text = $"\"{field.Text}\" isn't an app ID: Steamworks' number for the game, like 480.";
                _steamStatus.Classes.Set("log-error", true);
            }
        };
        _steamSdk.Committed += field =>
        {
            if (!_refreshing)
            {
                _shell.SetSteamworksSdk(field.Text.Trim());
            }
        };
        SteamSdkButton = new Button("Choose…") { HorizontalAlignment = HorizontalAlignment.Start };
        SteamSdkButton.Clicked += _ => _shell.ChooseSteamworksSdk();
        _steamCard = new BuildCard("Steam", "Packages start Steam with the game's app ID. The Steamworks SDK is this machine's, from Valve.",
            [ChoiceRow("App ID", _steamAppId), ChoiceRow("Steamworks SDK", _steamSdk), SteamSdkButton, _steamStatus], null, null);

        foreach (Toggle toggle in (Toggle[])[_linux, _windows, _macOS])
        {
            toggle.Changed += _ =>
            {
                if (!_refreshing)
                {
                    Change(build => build.Platforms = [.. PlatformToggles.Where(pair => pair.Toggle.IsOn).Select(pair => pair.Platform)]);
                }
            };
        }
        // One under another: three side by side don't fit the panel's usual width.
        StackPanel platforms = new() { Spacing = 4 };
        platforms.Add(_linux);
        platforms.Add(_windows);
        platforms.Add(_macOS);
        // Under the Platforms row, which they serve: each shown while its platform is ticked.
        StackPanel remotes = new() { Spacing = 10 };
        foreach (PackagePlatform platform in Enum.GetValues<PackagePlatform>().Where(platform => platform != Project.ThisPlatform))
        {
            RemoteCard card = new(this, platform);
            _remotes[platform] = card;
            remotes.Add(card.Section);
        }

        _bundleIdentifierHint.Classes.Add("hint");
        _bundleIdentifier.Committed += field =>
        {
            if (_refreshing)
            {
                return;
            }
            string identifier = field.Text.Trim();
            if (Packager.BundleIdentifierProblem(identifier) is { } problem)
            {
                _bundleIdentifierHint.Text = problem;
                _bundleIdentifierHint.Classes.Set("log-error", true);
            }
            else
            {
                Change(build => build.BundleIdentifier = identifier);
            }
        };
        StackPanel bundle = new() { Spacing = 4 };
        bundle.Add(ChoiceRow("Bundle Identifier", _bundleIdentifier));
        bundle.Add(_bundleIdentifierHint);
        _bundleIdentifierRow = bundle;

        StackPanel page = new() { Spacing = 10 };
        ScenesCard = new BuildCard("Scenes", "The first one starts the game.", [_scenes, SceneAdder], TakesScene, AddScene);
        IncludeCard = new BuildCard("Always Include", "Assets game code loads by ID, packed whether or not anything names them.",
            [_include, IncludeAdder], payload => IncludePath(payload) is not null, payload => AddInclude(IncludePath(payload)!));
        page.Add(ScenesCard);
        page.Add(IncludeCard);
        page.Add(new BuildCard("Build", "Builds the code, cooks, and packages the game with .NET for this platform.",
            [ChoiceRow("Platforms", platforms), remotes, ChoiceRow("Runtime", _runtime), ChoiceRow("Configuration", _configuration), ChoiceRow("Icon", _icon), _bundleIdentifierRow, ChoiceRow("UI Theme", _uiTheme), _readyToRun, _allowMods, _where, _lastBuild,
                BuildButton], null, null));
        page.Add(new BuildCard("Release", "Updates ship the release's Game.crpak as it was and a patch of what changed since.",
            [ChoiceRow("Version", _version), _versionProblem, ChoiceRow("Patch From", _patchFrom), MarkReleaseButton], null, null));
        page.Add(new BuildCard("DLC", "Content in its own archive, which the game mounts when the player has it.",
            [_dlc, AddDlcButton], null, null));
        page.Add(_steamCard);
        AddChild(new ScrollView { Content = page, Padding = new Thickness(8, 8, 8, 8) });
        Refresh();
    }

    /// <summary>Shows the open project's settings again (after another project opens, or a cook).</summary>
    internal void Refresh()
    {
        _shown = _shell.Project;
        _scenes.Clear();
        _include.Clear();
        _dlc.Clear();
        _lastBuild.Visibility = Visibility.Collapsed;
        if (_shown is not { } project)
        {
            _where.Text = "No project is open.";
            return;
        }
        BuildSettings build = project.Build;
        for (int i = 0; i < build.Scenes.Count; ++i)
        {
            int at = i;
            AssetEntry? scene = _shell.Database?.Find(build.Scenes[i]);
            _scenes.Add(Row($"{i + 1}", scene is null ? build.Scenes[i].ToString() : Path.GetFileNameWithoutExtension(scene.Path),
                scene is null ? null : FolderOf(scene.Path), start: i == 0,
                at > 0 ? () => Change(b => (b.Scenes[at - 1], b.Scenes[at]) = (b.Scenes[at], b.Scenes[at - 1])) : null,
                at + 1 < build.Scenes.Count ? () => Change(b => (b.Scenes[at], b.Scenes[at + 1]) = (b.Scenes[at + 1], b.Scenes[at])) : null,
                () => Change(b => b.Scenes.RemoveAt(at))));
        }
        if (build.Scenes.Count == 0)
        {
            _scenes.Add(Hint("No scenes yet: add one below, or drag one here from the Assets panel."));
        }
        for (int i = 0; i < build.Include.Count; ++i)
        {
            int at = i;
            string path = build.Include[i];
            (string name, string? detail) = IncludeRow(project, path);
            _include.Add(Row(null, name, detail, start: false, null, null, () => Change(b => b.Include.RemoveAt(at))));
        }
        if (build.Include.Count == 0)
        {
            _include.Add(Hint("Nothing yet: add an asset or folder below, or drag one here from the Assets panel."));
        }
        _refreshing = true;
        _readyToRun.IsOn = build.ReadyToRun;
        _allowMods.IsOn = build.AllowMods;
        _runtime.SelectedIndex = build.Runtime == PackageRuntime.NativeAot ? 1 : 0;
        _configuration.SelectedIndex = build.Configuration == PackageConfiguration.Development ? 1 : 0;
        // Crucible's, then the project's images by path.
        AssetEntry[] images = [.. (_shell.Database?.Assets ?? []).Where(asset => asset.Importer == "Texture" && asset.SubAssetName.Length == 0)
            .OrderBy(asset => asset.Path, StringComparer.OrdinalIgnoreCase)];
        _iconChoices = [AssetId.None, .. images.Select(image => image.Id)];
        _icon.Options = ["Crucible's", .. images.Select(image => image.Path)];
        int chosen = Array.IndexOf(_iconChoices, build.Icon);
        if (chosen < 0)
        {
            // An image no longer there: shown by ID, packaged with Crucible's.
            _iconChoices = [.. _iconChoices, build.Icon];
            _icon.Options = [.. _icon.Options, $"{build.Icon} (missing)"];
            chosen = _iconChoices.Length - 1;
        }
        _icon.SelectedIndex = chosen;
        // The default theme, then the project's styles by path.
        AssetEntry[] styles = [.. (_shell.Database?.Assets ?? []).Where(asset => asset.Importer == "Style")
            .OrderBy(asset => asset.Path, StringComparer.OrdinalIgnoreCase)];
        _uiThemeChoices = [AssetId.None, .. styles.Select(style => style.Id)];
        _uiTheme.Options = ["Default", .. styles.Select(style => style.Path)];
        int theme = Array.IndexOf(_uiThemeChoices, project.UITheme);
        if (theme < 0)
        {
            _uiThemeChoices = [.. _uiThemeChoices, project.UITheme];
            _uiTheme.Options = [.. _uiTheme.Options, $"{project.UITheme} (missing)"];
            theme = _uiThemeChoices.Length - 1;
        }
        _uiTheme.SelectedIndex = theme;
        _version.Text = build.Version;
        _versionProblem.Visibility = Visibility.Collapsed;
        _releases = Releases(project);
        string[] patchOptions = ["None (a full build)", .. _releases.Select(release => $"Release {release}")];
        int patching = Array.IndexOf(_releases, build.PatchFrom);
        if (patching < 0 && build.PatchFrom.Length > 0)
        {
            _releases = [.. _releases, build.PatchFrom];
            patchOptions = [.. patchOptions, $"Release {build.PatchFrom} (not kept)"];
            patching = _releases.Length - 1;
        }
        _patchFrom.Options = patchOptions;
        _patchFrom.SelectedIndex = patching + 1;
        // Platforms, and each other platform's machine card while it's built.
        foreach ((PackagePlatform platform, Toggle toggle) in PlatformToggles)
        {
            toggle.IsOn = project.PackagePlatforms.Contains(platform);
        }
        foreach ((PackagePlatform platform, RemoteCard card) in _remotes)
        {
            card.Section.Visibility = project.PackagePlatforms.Contains(platform) ? Visibility.Visible : Visibility.Collapsed;
            card.Host.Text = _shell.Settings.RemoteMachines.GetValueOrDefault(platform)?.Host ?? "";
            card.Editor.Text = _shell.Settings.RemoteMachines.GetValueOrDefault(platform)?.Editor ?? "";
        }
        // The bundle identifier, while a macOS package is built.
        _bundleIdentifierRow.Visibility = project.PackagePlatforms.Contains(PackagePlatform.MacOS) ? Visibility.Visible : Visibility.Collapsed;
        _bundleIdentifier.Text = build.BundleIdentifier;
        _bundleIdentifierHint.Text = build.BundleIdentifier.Length > 0
            ? "The macOS app's identity: its preferences and permissions are kept under it."
            : $"Empty: {Packager.DefaultBundleIdentifier(GameBuilder.Sanitize(project.Name))}, enough for ad-hoc signing; Developer ID needs the game's own, like com.studio.mygame.";
        _bundleIdentifierHint.Classes.Set("log-error", false);
        // Steam's card, for a project using the official Steam plugin.
        _steamCard.Visibility = project.PluginNamed("Steam") is { IsOfficial: true } ? Visibility.Visible : Visibility.Collapsed;
        _steamAppId.Text = build.SteamAppId == 0 ? "" : build.SteamAppId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _steamSdk.Text = _shell.Settings.SteamworksSdk ?? "";
        string? sdkProblem = Packager.SteamLibraryProblem(_shell.Settings.SteamworksSdk);
        _steamStatus.Text = build.SteamAppId == 0 ? "Not on Steam: no app ID."
            : sdkProblem ?? $"Packages get {Path.GetFileName(Packager.SteamLibrary(_shell.Settings.SteamworksSdk!))} from the SDK" +
              (project.Input.IsNone ? "." : ", and SteamInput/ Steam Input's in-game actions file to upload.");
        _steamStatus.Classes.Set("log-error", build.SteamAppId != 0 && sdkProblem is not null);
        _refreshing = false;
        RefreshDlc(project);
        // ReadyToRun is the JIT's: NativeAOT compiles everything ahead anyway.
        _readyToRun.State = (_readyToRun.State & ~UIState.Disabled) |
                            (build.Runtime == PackageRuntime.Jit ? 0 : UIState.Disabled);
        _where.Text = $"Writes the package to {Path.GetRelativePath(project.Root, project.PackageFolder).Replace('\\', '/')}" +
                      (Project.ThisPlatform == PackagePlatform.MacOS ? $"/{project.AppBundleName}." : ".");
        if (_shell.LastBuild is { } last)
        {
            int problems = last.Result.Errors.Count;
            _lastBuild.Text = last.Result.Succeeded && last.Result.Cook is null
                ? $"Last build: on the other machine, {Size(last.Result.Size)} in all, at {last.At:HH:mm}"
                : last.Result.Succeeded
                ? last.Result.Cook!.Patched is int patched
                    ? $"Last build: an update, {patched} assets in its patch, {Size(last.Result.Size)} in all, at {last.At:HH:mm}"
                    : $"Last build: {last.Result.Cook!.AssetCount} assets, {Size(last.Result.Size)} in all, at {last.At:HH:mm}"
                : $"Last build failed: {problems} {(problems == 1 ? "problem" : "problems")}, see the Log";
            _lastBuild.Classes.Set("log-error", !last.Result.Succeeded);
            _lastBuild.Visibility = Visibility.Visible;
        }
    }

    /// <summary>Whether it shows another project than the open one.</summary>
    internal bool IsStale => !ReferenceEquals(_shown, _shell.Project);

    // For BuildSettingsChecks.
    internal AddPicker SceneAdder { get; }

    internal AddPicker IncludeAdder { get; }

    internal Button BuildButton { get; }

    internal Toggle ReadyToRunToggle => _readyToRun;

    internal Toggle AllowModsToggle => _allowMods;

    internal ComboBox IconChoice => _icon;

    internal ComboBox RuntimeChoice => _runtime;

    internal ComboBox ConfigurationChoice => _configuration;

    internal TextField VersionField => _version;

    internal ComboBox PatchFromChoice => _patchFrom;

    internal Button MarkReleaseButton { get; }

    internal TextField SteamAppIdField => _steamAppId;

    internal TextField BundleIdentifierField => _bundleIdentifier;

    internal Label BundleIdentifierHint => _bundleIdentifierHint;

    internal UIElement BundleIdentifierRow => _bundleIdentifierRow;

    internal TextField SteamSdkField => _steamSdk;

    internal Button SteamSdkButton { get; }

    internal Label SteamStatus => _steamStatus;

    internal UIElement SteamCard => _steamCard;

    internal Toggle LinuxToggle => _linux;

    internal Toggle WindowsToggle => _windows;

    internal Toggle MacOSToggle => _macOS;

    /// <summary>The platforms' toggles, in the row's order.</summary>
    internal (PackagePlatform Platform, Toggle Toggle)[] PlatformToggles =>
        [(PackagePlatform.Linux, _linux), (PackagePlatform.Windows, _windows), (PackagePlatform.MacOS, _macOS)];

    internal Toggle ToggleFor(PackagePlatform platform) => PlatformToggles.First(pair => pair.Platform == platform).Toggle;

    /// <summary>The card of the machine building <paramref name="platform"/>'s packages; none for this machine's own.</summary>
    internal RemoteCard RemoteFor(PackagePlatform platform) => _remotes[platform];

    /// <summary>A machine card's title: "Windows Machine", "MacOS Machine".</summary>
    internal static string RemoteCardTitle(PackagePlatform platform) => $"{platform} Machine";

    /// <summary>
    /// The card of the machine that builds one platform's packages (ADR
    /// 0146, 0181): its host and Crucible there, kept in the editor's
    /// settings as they're committed, and Check Connection.
    /// </summary>
    internal sealed class RemoteCard
    {
        public RemoteCard(BuildSettingsPanel panel, PackagePlatform platform)
        {
            Platform = platform;
            void Set()
            {
                if (!panel._refreshing)
                {
                    panel._shell.SetRemoteMachine(platform, Host.Text.Trim(), Editor.Text.Trim());
                }
            }
            Host.Committed += _ => Set();
            Editor.Committed += _ => Set();
            CheckConnectionButton = new Button("Check Connection") { HorizontalAlignment = HorizontalAlignment.Start };
            CheckConnectionButton.Clicked += _ =>
            {
                Status.Text = panel._shell.CheckRemoteMachine(platform);
                Status.Classes.Set("log-error", !Status.Text.StartsWith("Connected", StringComparison.Ordinal));
            };
            string reach = platform == PackagePlatform.Linux ? "an SSH host (user@pc), or wsl" : "an SSH host (user@pc)";
            Section = new BuildCard(RemoteCardTitle(platform),
                $"Builds the {platform} package: {reach}, and the Crucible editor there, the same build as this one.",
                [ChoiceRow("Host", Host), ChoiceRow("Crucible There", Editor), CheckConnectionButton, Status], null, null);
            Section.Classes.Add("remote-section");
        }

        public PackagePlatform Platform { get; }

        public UIElement Section { get; }

        public TextField Host { get; } = new() { MinWidth = 120 };

        public TextField Editor { get; } = new() { MinWidth = 120 };

        public Button CheckConnectionButton { get; }

        public Label Status { get; } = new() { Wrap = true };
    }

    internal Button AddDlcButton { get; }

    internal StackPanel DlcSections => _dlc;

    // The releases kept in the project, oldest first.
    private static string[] Releases(Project project) =>
        Directory.Exists(project.ReleasesFolder)
            ? [.. Directory.EnumerateDirectories(project.ReleasesFolder)
                .Where(folder => File.Exists(Path.Combine(folder, ReleaseRecord.FileName)))
                .Select(Path.GetFileName).OfType<string>()
                .OrderBy(name => ReleaseRecord.ParseVersion(name) ?? new Version(0, 0, 0))]
            : [];

    private static string NewDlcName(BuildSettings build)
    {
        for (int n = 1; ; ++n)
        {
            string name = $"DLC{n}";
            if (!build.Dlc.Any(dlc => string.Equals(dlc.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                return name;
            }
        }
    }

    // Each DLC: its name, its scenes and Always Include (added from
    // drop-downs or dropped from the Assets panel), and Remove.
    private void RefreshDlc(Project project)
    {
        List<DlcBuild> dlcs = project.Build.Dlc;
        for (int d = 0; d < dlcs.Count; ++d)
        {
            int at = d;
            DlcBuild dlc = dlcs[d];
            TextField name = new() { Text = dlc.Name, MinWidth = 160 };
            name.Committed += field => Change(build => build.Dlc[at].Name = field.Text.Trim());
            Button remove = new("Remove DLC") { HorizontalAlignment = HorizontalAlignment.Start };
            remove.Clicked += _ => Change(build => build.Dlc.RemoveAt(at));
            StackPanel scenes = new() { Spacing = 3 };
            for (int i = 0; i < dlc.Scenes.Count; ++i)
            {
                int scene = i;
                AssetEntry? entry = _shell.Database?.Find(dlc.Scenes[i]);
                scenes.Add(Row(null, entry is null ? dlc.Scenes[i].ToString() : Path.GetFileNameWithoutExtension(entry.Path),
                    entry is null ? null : FolderOf(entry.Path), start: false, null, null,
                    () => Change(build => build.Dlc[at].Scenes.RemoveAt(scene))));
            }
            StackPanel include = new() { Spacing = 3 };
            for (int i = 0; i < dlc.Include.Count; ++i)
            {
                int included = i;
                (string shown, string? detail) = IncludeRow(project, dlc.Include[i]);
                include.Add(Row(null, shown, detail, start: false, null, null,
                    () => Change(build => build.Dlc[at].Include.RemoveAt(included))));
            }
            AddPicker addScene = new("Add scene…", () => [.. (_shell.Database?.Assets ?? [])
                .Where(asset => IsScene(asset.Path) && !dlc.Scenes.Contains(asset.Id))
                .OrderBy(asset => asset.Path, StringComparer.Ordinal)
                .Select(asset => (asset.Path, (Action)(() => Change(build => build.Dlc[at].Scenes.Add(asset.Id)))))]);
            AddPicker addInclude = new("Add asset or folder…", () => [.. IncludeChoices()
                .Select(choice => (choice.Label, (Action)(() =>
                {
                    string path = choice.Label.EndsWith('/') ? choice.Label[..^1] : choice.Label;
                    Change(build =>
                    {
                        if (!build.Dlc[at].Include.Contains(path))
                        {
                            build.Dlc[at].Include.Add(path);
                        }
                    });
                })))]);
            BuildCard section = new(null, null, [ChoiceRow("Name", name), scenes, addScene, include, addInclude, remove],
                payload => payload is AssetDrag drag && IsScene(drag.Path) || IncludePath(payload) is not null,
                payload => Change(build =>
                {
                    if (payload is AssetDrag drag && IsScene(drag.Path))
                    {
                        if (!build.Dlc[at].Scenes.Contains(drag.Id))
                        {
                            build.Dlc[at].Scenes.Add(drag.Id);
                        }
                    }
                    else if (IncludePath(payload) is { } path && !build.Dlc[at].Include.Contains(path))
                    {
                        build.Dlc[at].Include.Add(path);
                    }
                }));
            section.Classes.Add("dlc-section");
            _dlc.Add(section);
        }
        if (dlcs.Count == 0)
        {
            _dlc.Add(Hint("No DLC."));
        }
    }

    // A label beside its drop-down.
    private static DockPanel ChoiceRow(string name, UIElement choice)
    {
        DockPanel row = new();
        Label label = new(name) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        DockPanel.SetDock(label, Dock.Left);
        row.Add(label);
        row.Add(choice);
        return row;
    }

    internal UIElement ScenesCard { get; }

    internal UIElement IncludeCard { get; }

    internal StackPanel SceneRows => _scenes;

    internal StackPanel IncludeRows => _include;

    internal Label LastBuildLine => _lastBuild;

    // The project's scenes not in the list yet.
    private (string Label, Action Pick)[] SceneChoices()
    {
        if (_shell.Database is not { } database || _shell.Project is not { } project)
        {
            return [];
        }
        return [.. database.Assets
            .Where(asset => IsScene(asset.Path) && !project.Build.Scenes.Contains(asset.Id))
            .OrderBy(asset => asset.Path, StringComparer.Ordinal)
            .Select(asset => (asset.Path, (Action)(() => AddScene(new AssetDrag(asset.Id, asset.Path)))))];
    }

    // The project's folders, then its assets, that aren't in the list yet.
    private (string Label, Action Pick)[] IncludeChoices()
    {
        if (_shell.Database is not { } database || _shell.Project is not { } project)
        {
            return [];
        }
        List<(string, Action)> choices = [];
        // The game's folders, then each plugin's, itself included (ADR 0118).
        foreach ((string root, string prefix) in project.AssetRoots().Where(root => Directory.Exists(root.Folder)))
        {
            IEnumerable<string> folders = prefix.Length == 0 ? Folders(root, "") : [prefix, .. Folders(root, prefix)];
            foreach (string folder in folders.Where(folder => !project.Build.Include.Contains(folder)))
            {
                choices.Add((folder.EndsWith(AssetPaths.PluginSeparator) ? folder : folder + "/", () => AddInclude(folder)));
            }
        }
        foreach (AssetEntry asset in database.Assets.Where(asset => !project.Build.Include.Contains(asset.Path))
                     .OrderBy(asset => asset.Path, StringComparer.Ordinal))
        {
            choices.Add((asset.Path, () => AddInclude(asset.Path)));
        }
        return [.. choices];
    }

    private static IEnumerable<string> Folders(string root, string folder)
    {
        string full = Path.Combine(root, AssetPaths.WithinRoot(folder));
        foreach (string directory in Directory.EnumerateDirectories(full).Where(AssetsPanel.Visible).Order(StringComparer.Ordinal))
        {
            string path = AssetPaths.Join(folder, Path.GetFileName(directory));
            yield return path;
            foreach (string inner in Folders(root, path))
            {
                yield return inner;
            }
        }
    }

    private bool TakesScene(object payload) =>
        payload is AssetDrag drag && IsScene(drag.Path) && _shell.Database?.Find(drag.Id) is not null;

    private void AddScene(object payload)
    {
        if (payload is not AssetDrag drag)
        {
            return;
        }
        Change(build =>
        {
            if (!build.Scenes.Contains(drag.Id))
            {
                build.Scenes.Add(drag.Id);
            }
        });
    }

    // What a drop on Always Include adds: an asset's path, or a folder's.
    private string? IncludePath(object payload) => payload switch
    {
        AssetDrag drag when _shell.Database?.Find(drag.Id) is not null => drag.Path,
        FolderDrag folder => folder.Path,
        _ => null,
    };

    private void AddInclude(string path) => Change(build =>
    {
        if (!build.Include.Contains(path))
        {
            build.Include.Add(path);
        }
    });

    // An include entry's name and what it is: a folder and how many assets
    // it covers, an asset and its folder, or neither any more.
    private (string Name, string? Detail) IncludeRow(Project project, string path)
    {
        string name = path.Contains('/', StringComparison.Ordinal) ? path[(path.LastIndexOf('/') + 1)..] : path;
        if (Directory.Exists(project.FileOf(path)))
        {
            string prefix = path.EndsWith(AssetPaths.PluginSeparator) ? path : path + "/";
            int count = _shell.Database?.Assets.Count(asset => asset.Path.StartsWith(prefix, StringComparison.Ordinal)) ?? 0;
            return (name.EndsWith(AssetPaths.PluginSeparator) ? name : name + "/", $"{FolderOf(path)}folder, {count} {(count == 1 ? "asset" : "assets")}");
        }
        return _shell.Database?.Find(path) is not null ? (name, FolderOf(path)) : (name, null);
    }

    // A copy of the settings, changed, saved, and shown.
    private void Change(Action<BuildSettings> change)
    {
        if (_shell.Project is not { } project)
        {
            return;
        }
        BuildSettings build = Copy(project.Build);
        change(build);
        project.SaveBuild(build);
        Refresh();
    }

    // A copy to change: every field, so a change to one keeps the rest.
    internal static BuildSettings Copy(BuildSettings build) => new()
    {
        Scenes = [.. build.Scenes],
        Include = [.. build.Include],
        ReadyToRun = build.ReadyToRun,
        Runtime = build.Runtime,
        Configuration = build.Configuration,
        Icon = build.Icon,
        Version = build.Version,
        PatchFrom = build.PatchFrom,
        Dlc = [.. build.Dlc.Select(dlc => new DlcBuild { Name = dlc.Name, Scenes = [.. dlc.Scenes], Include = [.. dlc.Include] })],
        AllowMods = build.AllowMods,
        SteamAppId = build.SteamAppId,
        Platforms = [.. build.Platforms],
        BundleIdentifier = build.BundleIdentifier,
    };

    private static bool IsScene(string path) => path.EndsWith(Crucible.Scenes.Scene.Extension, StringComparison.OrdinalIgnoreCase);

    private static string FolderOf(string path) => path.Contains('/', StringComparison.Ordinal) ? path[..(path.LastIndexOf('/') + 1)] : "";

    private static string Size(long bytes) =>
        bytes < 1024 * 1024 ? $"{Math.Max(bytes / 1024.0, 1):0} KB" : $"{bytes / 1024.0 / 1024.0:0.0} MB";

    private static Label Hint(string text)
    {
        Label label = new(text) { Wrap = true };
        label.Classes.Add("hint");
        return label;
    }

    // A row: its number (scenes), its name bright and its folder muted (or
    // "not found" in red), a Start tag after the first scene's name, and
    // icon buttons.
    private static UIElement Row(string? index, string name, string? detail, bool start, Action? up, Action? down, Action remove)
    {
        DockPanel row = new();
        row.Classes.Add("build-row");
        if (index is not null)
        {
            Label number = new(index) { VerticalAlignment = VerticalAlignment.Center };
            number.Classes.Add("row-index");
            DockPanel.SetDock(number, Dock.Left);
            row.Add(number);
        }
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        if (index is not null)
        {
            buttons.Add(Icon("arrow-up", "Move Up", up));
            buttons.Add(Icon("arrow-down", "Move Down", down));
        }
        buttons.Add(Icon("x", "Remove", remove));
        DockPanel.SetDock(buttons, Dock.Right);
        row.Add(buttons);
        // Clipped, so a long name in a narrow panel stops short of the buttons.
        StackPanel text = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };
        text.Add(new Label(name) { VerticalAlignment = VerticalAlignment.Center });
        if (start)
        {
            Label tag = new("Start") { VerticalAlignment = VerticalAlignment.Center };
            tag.Classes.Add("start-tag");
            text.Add(tag);
        }
        Label about = new(detail ?? "not found") { VerticalAlignment = VerticalAlignment.Center };
        about.Classes.Add(detail is null ? "log-error" : "row-detail");
        text.Add(about);
        row.Add(text);
        return row;
    }

    private static IconButton Icon(string shows, string toolTip, Action? clicked)
    {
        IconButton button = new(shows, toolTip);
        if (clicked is null)
        {
            button.State |= UIState.Disabled;
        }
        button.Clicked += _ => clicked?.Invoke();
        return button;
    }

    /// <summary>
    /// One of the window's sections: a title, a muted hint, its content; it
    /// takes the drops <c>takes</c> accepts (outlined while one is over it).
    /// </summary>
    private sealed class BuildCard : UIElement
    {
        private readonly Func<object, bool>? _takes;
        private readonly Action<object>? _drop;

        public BuildCard(string? title, string? hint, UIElement[] content, Func<object, bool>? takes, Action<object>? drop)
        {
            _takes = takes;
            _drop = drop;
            AllowDrop = takes is not null;
            StackPanel body = new() { Spacing = 6 };
            if (title is not null)
            {
                Label heading = new(title);
                heading.Classes.Add("card-title");
                body.Add(heading);
            }
            if (hint is not null)
            {
                body.Add(Hint(hint));
            }
            foreach (UIElement element in content)
            {
                body.Add(element);
            }
            AddChild(body);
        }

        protected override void OnDragOver(DragEvent e)
        {
            e.Accepted = _takes?.Invoke(e.Payload) == true;
            Classes.Set("drop-over", e.Accepted);
        }

        protected override void OnDragLeave(DragEvent e) => Classes.Remove("drop-over");

        protected override void OnDrop(DragEvent e)
        {
            Classes.Remove("drop-over");
            _drop?.Invoke(e.Payload);
        }
    }
}

/// <summary>
/// A drop-down that keeps its label ("Add scene…"): its choices are read
/// each time it opens, and picking one runs it.
/// </summary>
internal sealed class AddPicker : ComboBox
{
    private (string Label, Action Pick)[] _choices = [];

    public AddPicker(string text, Func<(string Label, Action Pick)[]> choices)
    {
        ComboBoxArrow arrow = new() { VerticalAlignment = VerticalAlignment.Center };
        DockPanel row = new();
        DockPanel.SetDock(arrow, Dock.Right);
        row.Add(arrow);
        row.Add(new Label(text) { VerticalAlignment = VerticalAlignment.Center });
        Content = row;
        Opening += _ =>
        {
            _choices = choices();
            Options = _choices.Length > 0 ? [.. _choices.Select(choice => choice.Label)] : ["Nothing left to add"];
        };
        SelectionChanged += _ =>
        {
            int picked = SelectedIndex;
            if (picked < 0)
            {
                return;
            }
            SelectedIndex = -1;
            if (picked < _choices.Length)
            {
                _choices[picked].Pick();
            }
        };
    }
}
