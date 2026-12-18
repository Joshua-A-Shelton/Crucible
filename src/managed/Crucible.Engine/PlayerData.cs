namespace Crucible;

/// <summary>
/// A packaged game's folder for the player's own files (ADR 0142, 0144):
/// saves, bindings, mods, and the log. %LOCALAPPDATA%\&lt;Game&gt; on Windows;
/// $XDG_DATA_HOME/&lt;Game&gt; (~/.local/share/&lt;Game&gt;) on Linux;
/// ~/Library/Application Support/&lt;Game&gt; on macOS (ADR 0181); the game
/// named after its executable.
/// </summary>
public static class PlayerData
{
    /// <summary>The folder for a packaged game (one run from its archive); null otherwise, or if there's no place for it.</summary>
    public static string? Folder
    {
        get
        {
            if (Hosting.ProjectStartup.OpenedArchive is null || Environment.ProcessPath is not { } process)
            {
                return null;
            }
            string? data = OperatingSystem.IsWindows()
                ? Environment.GetEnvironmentVariable("LOCALAPPDATA")
                : OperatingSystem.IsMacOS()
                ? Environment.GetEnvironmentVariable("HOME") is { Length: > 0 } macHome
                    ? Path.Combine(macHome, "Library", "Application Support")
                    : null
                : Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } xdg && xdg.StartsWith('/')
                    ? xdg
                    : Environment.GetEnvironmentVariable("HOME") is { Length: > 0 } home
                        ? Path.Combine(home, ".local", "share")
                        : null;
            return data is null ? null : Path.Combine(data, Path.GetFileNameWithoutExtension(process));
        }
    }
}
