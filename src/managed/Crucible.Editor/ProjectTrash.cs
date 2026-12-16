using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Crucible.Editor;

/// <summary>
/// The start screen's Delete Project… (ADR 0166): a project's folder moved
/// to the system's Trash (the Recycle Bin on Windows), where it can be
/// restored, never deleted outright; and Show in Folder.
/// </summary>
internal static class ProjectTrash
{
    /// <summary>What the Trash is called on this system.</summary>
    public static string TrashName => OperatingSystem.IsWindows() ? "Recycle Bin" : "Trash";

    /// <summary>Moves a folder to the Trash; null when done, else why it wasn't (nothing is changed then).</summary>
    public static string? MoveToTrash(string folder)
    {
        folder = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);
        if (!Directory.Exists(folder))
        {
            return $"{folder} isn't there";
        }
        try
        {
            if (OperatingSystem.IsWindows())
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(folder,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                return null;
            }
            return MoveToFreedesktopTrash(folder);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or OperationCanceledException)
        {
            return exception.Message;
        }
    }

    // The freedesktop.org Trash specification, in the user's home trash: the
    // folder goes into files/ under a free name, and info/<name>.trashinfo
    // says where it came from and when, which file managers read to restore
    // it. A folder on another file system than the trash isn't moved (the
    // spec puts it in that file system's own trash, which isn't done here).
    private static string? MoveToFreedesktopTrash(string folder)
    {
        string dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } data
            ? data
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        string trash = Path.Combine(dataHome, "Trash");
        string files = Path.Combine(trash, "files"), info = Path.Combine(trash, "info");
        Directory.CreateDirectory(files);
        Directory.CreateDirectory(info);

        string name = Path.GetFileName(folder);
        string infoFile;
        for (int n = 1; ; ++n)
        {
            string candidate = n == 1 ? name : $"{name}.{n}";
            infoFile = Path.Combine(info, candidate + ".trashinfo");
            // Made new, so another program trashing the same name at once gets the next.
            try
            {
                using FileStream stream = new(infoFile, FileMode.CreateNew, FileAccess.Write);
                byte[] text = Encoding.UTF8.GetBytes(
                    $"[Trash Info]\nPath={EncodePath(folder)}\nDeletionDate={DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)}\n");
                stream.Write(text);
            }
            catch (IOException) when (File.Exists(infoFile))
            {
                continue;
            }
            if (Directory.Exists(Path.Combine(files, candidate)) || File.Exists(Path.Combine(files, candidate)))
            {
                File.Delete(infoFile);
                continue;
            }
            name = candidate;
            break;
        }
        try
        {
            Directory.Move(folder, Path.Combine(files, name));
            return null;
        }
        catch (IOException exception)
        {
            File.Delete(infoFile);
            return Directory.Exists(folder)
                ? $"it can't be moved to the Trash ({exception.Message}); it may be on another drive"
                : exception.Message;
        }
    }

    // The spec's Path: the absolute path, percent-encoded as in a URL, '/' kept.
    internal static string EncodePath(string path)
    {
        StringBuilder encoded = new();
        foreach (byte b in Encoding.UTF8.GetBytes(path))
        {
            char c = (char)b;
            if (b < 0x80 && (char.IsAsciiLetterOrDigit(c) || c is '/' or '-' or '_' or '.' or '~'))
            {
                encoded.Append(c);
            }
            else
            {
                encoded.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
            }
        }
        return encoded.ToString();
    }

    /// <summary>Opens a folder in the system's file manager.</summary>
    public static void ShowInFolder(string folder)
    {
        try
        {
            Process.Start(new ProcessStartInfo(OperatingSystem.IsWindows() ? "explorer.exe" : "xdg-open")
            {
                ArgumentList = { folder },
                UseShellExecute = false,
            })?.Dispose();
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Shell.Current?.Log($"Can't show {folder}: {exception.Message}");
        }
    }
}
