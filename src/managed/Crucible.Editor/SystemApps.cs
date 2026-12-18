using System.ComponentModel;
using System.Diagnostics;

namespace Crucible.Editor;

/// <summary>
/// Opening a file outside the editor (ADR 0173): Assets' Open in Default App
/// and Show in Folder.
/// </summary>
internal static class SystemApps
{
    // Windows' "No application is associated with the specified file".
    private const int NoAssociation = 1155;

    /// <summary>Opens a file in the system's own app for its kind.</summary>
    public static void OpenInDefaultApp(string file)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    Process.Start(new ProcessStartInfo(file) { UseShellExecute = true })?.Dispose();
                }
                catch (Win32Exception exception) when (exception.NativeErrorCode == NoAssociation)
                {
                    // A kind Windows doesn't know (a .crstyle): it asks which app, as Explorer does.
                    Process.Start(new ProcessStartInfo(file) { UseShellExecute = true, Verb = "openas" })?.Dispose();
                }
            }
            else if (OperatingSystem.IsMacOS())
            {
                // A kind no app claims (a .crstyle) fails at once; Crucible's
                // own kinds are text, so the default text editor instead.
                using Process? opened = Process.Start(new ProcessStartInfo("open") { ArgumentList = { file }, UseShellExecute = false });
                if (opened is not null && opened.WaitForExit(2000) && opened.ExitCode != 0)
                {
                    Process.Start(new ProcessStartInfo("open") { ArgumentList = { "-t", file }, UseShellExecute = false })?.Dispose();
                }
            }
            else
            {
                Start("xdg-open", file);
            }
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            Shell.Current?.Log($"Can't open {file}: {exception.Message}");
        }
    }

    /// <summary>Opens the system's file manager at a file, selecting it where the file manager can.</summary>
    public static void ShowInFolder(string file)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                // Explorer takes "/select," and the path as one argument.
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = false })?.Dispose();
                return;
            }
            if (OperatingSystem.IsMacOS())
            {
                // Finder, the file selected.
                Process.Start(new ProcessStartInfo("open") { ArgumentList = { "-R", file }, UseShellExecute = false })?.Dispose();
                return;
            }
            // The freedesktop file manager interface selects the file (Files, Dolphin, Thunar, Nemo...); without
            // one, the folder opens.
            using Process? asked = Process.Start(new ProcessStartInfo("dbus-send")
            {
                ArgumentList =
                {
                    "--session", "--print-reply", "--dest=org.freedesktop.FileManager1", "--type=method_call",
                    "/org/freedesktop/FileManager1", "org.freedesktop.FileManager1.ShowItems",
                    $"array:string:file://{ProjectTrash.EncodePath(Path.GetFullPath(file))}", "string:",
                },
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (asked is not null && asked.WaitForExit(2000) && asked.ExitCode == 0)
            {
                return;
            }
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            // No dbus-send: the folder instead.
        }
        ProjectTrash.ShowInFolder(Path.GetDirectoryName(file) ?? file);
    }

    private static void Start(string program, string argument) =>
        Process.Start(new ProcessStartInfo(program) { ArgumentList = { argument }, UseShellExecute = false })?.Dispose();
}
