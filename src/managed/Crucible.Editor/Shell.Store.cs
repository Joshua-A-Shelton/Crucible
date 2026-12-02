namespace Crucible.Editor;

// Stores (ADR 0145): this machine's Steamworks SDK, which Build copies
// steam_api from into the packages of games on Steam; chosen in Build
// Settings' Steam card and kept in the editor's settings.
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
}
