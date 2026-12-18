using Crucible.Assets;

namespace Crucible.Editor;

// This machine's own settings for builds, kept in the editor's settings and
// set in Build Settings' cards: the Steamworks SDK (ADR 0145), which Build
// copies steam_api from into the packages of games on Steam; and the other
// machine (ADR 0146), which builds the other platform's packages.
internal sealed partial class Shell
{
    private bool _choosingSteamSdk;

    /// <summary>Asks for the Steamworks SDK's folder (the platform's folder dialog).</summary>
    internal void ChooseSteamworksSdk()
    {
        _choosingSteamSdk = true;
        Platform.Api.ShowOpenFolderDialog(Main.Window, Settings.SteamworksSdk ?? "");
    }

    /// <summary>Sets this machine's Steamworks SDK folder (empty: none), saved with the editor's settings.</summary>
    internal void SetSteamworksSdk(string folder)
    {
        Settings.SteamworksSdk = folder.Length == 0 ? null : Path.GetFullPath(folder);
        SaveSettings();
        if (Settings.SteamworksSdk is { } sdk && Packager.SteamLibraryProblem(sdk) is { } problem)
        {
            LogWarning(problem);
        }
        if (_open.GetValueOrDefault("BuildSettings") is BuildSettingsPanel panel)
        {
            panel.Refresh();
        }
    }

    // The folder dialog's answer, if it was asking for the SDK.
    private bool SteamSdkChosen(string? answer)
    {
        if (!_choosingSteamSdk)
        {
            return false;
        }
        _choosingSteamSdk = false;
        if (answer is not null)
        {
            SetSteamworksSdk(answer);
        }
        return true;
    }

    /// <summary>Sets the machine building <paramref name="platform"/>'s packages (ADR 0146, 0181), kept in the editor's settings; an empty host forgets it.</summary>
    internal void SetRemoteMachine(PackagePlatform platform, string host, string editor)
    {
        if (host.Length == 0)
        {
            Settings.RemoteMachines.Remove(platform);
        }
        else
        {
            Settings.RemoteMachines[platform] = new RemoteMachine
            {
                Host = host,
                Editor = editor,
                // Its folder kept for the same machine; another starts at the default.
                Folder = Settings.RemoteMachines.GetValueOrDefault(platform) is { } old && old.Host == host
                    ? old.Folder : RemoteMachine.DefaultFolder,
            };
        }
        SaveSettings();
        if (_open.GetValueOrDefault("BuildSettings") is BuildSettingsPanel panel)
        {
            panel.Refresh();
        }
    }

    /// <summary>Asks the machine building <paramref name="wanted"/>'s packages which Crucible it has (ADR 0146); says what it found.</summary>
    internal string CheckRemoteMachine(PackagePlatform wanted)
    {
        if (Settings.RemoteMachines.GetValueOrDefault(wanted) is not { } machine)
        {
            return $"No {wanted.DisplayName()} machine is set: its host, and its Crucible editor there.";
        }
        (string? build, PackagePlatform platform, string? problem) = new RemoteBuild(machine, Log).Identify();
        return problem is not null ? $"Can't reach {machine.Host}: {problem}"
            : platform != wanted ? $"{machine.Host} is {platform.DisplayName()}, not {wanted.DisplayName()}: set a {wanted.DisplayName()} machine."
            : build != CrucibleVersion.Build ? $"{machine.Host} ({platform.DisplayName()}) has another Crucible build ({build}; this is {CrucibleVersion.Build}): build the same engine there."
            : $"Connected: {machine.Host} builds {platform.DisplayName()} packages with this same Crucible build.";
    }
}
