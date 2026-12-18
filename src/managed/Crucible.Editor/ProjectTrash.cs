using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Crucible.Editor;

/// <summary>
/// The start screen's Delete Project… (ADR 0166): a project's folder moved
/// to the system's Trash (the Recycle Bin on Windows), where it can be
/// restored, never deleted outright; and Show in Folder.
/// </summary>
internal static partial class ProjectTrash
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
            if (OperatingSystem.IsMacOS())
            {
                return MoveToMacTrash(folder);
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

    // macOS (ADR 0181): Foundation's NSFileManager, through the Objective-C
    // runtime, moves it to the Trash as Finder does, so Put Back restores
    // it; scripting Finder instead would ask the user for permission first.
    [SupportedOSPlatform("macos")]
    private static string? MoveToMacTrash(string folder)
    {
        NativeLibrary.Load("/System/Library/Frameworks/Foundation.framework/Foundation");
        nint pool = ObjC.objc_autoreleasePoolPush();
        try
        {
            nint path = ObjC.SendString(ObjC.objc_getClass("NSString"), ObjC.sel_registerName("stringWithUTF8String:"), folder);
            nint url = ObjC.SendBool(ObjC.objc_getClass("NSURL"), ObjC.sel_registerName("fileURLWithPath:isDirectory:"), path, true);
            nint manager = ObjC.Send(ObjC.objc_getClass("NSFileManager"), ObjC.sel_registerName("defaultManager"));
            if (ObjC.SendTrash(manager, ObjC.sel_registerName("trashItemAtURL:resultingItemURL:error:"), url, 0, out nint error))
            {
                return null;
            }
            nint description = error == 0 ? 0 : ObjC.Send(error, ObjC.sel_registerName("localizedDescription"));
            nint text = description == 0 ? 0 : ObjC.Send(description, ObjC.sel_registerName("UTF8String"));
            return text == 0 ? "it can't be moved to the Trash" : Marshal.PtrToStringUTF8(text);
        }
        finally
        {
            ObjC.objc_autoreleasePoolPop(pool);
        }
    }

    // The runtime's calls; objc_msgSend takes each method's own arguments,
    // so it's declared once per shape. The editor runs on the JIT (ADR 0016),
    // where these marshal as they are.
    [SupportedOSPlatform("macos")]
    private static class ObjC
    {
        private const string Library = "/usr/lib/libobjc.A.dylib";

        [DllImport(Library)]
        public static extern nint objc_getClass([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

        [DllImport(Library)]
        public static extern nint sel_registerName([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

        [DllImport(Library)]
        public static extern nint objc_autoreleasePoolPush();

        [DllImport(Library)]
        public static extern void objc_autoreleasePoolPop(nint pool);

        [DllImport(Library, EntryPoint = "objc_msgSend")]
        public static extern nint Send(nint receiver, nint selector);

        [DllImport(Library, EntryPoint = "objc_msgSend")]
        public static extern nint SendString(nint receiver, nint selector, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);

        [DllImport(Library, EntryPoint = "objc_msgSend")]
        public static extern nint SendBool(nint receiver, nint selector, nint argument, [MarshalAs(UnmanagedType.U1)] bool flag);

        [DllImport(Library, EntryPoint = "objc_msgSend")]
        [return: MarshalAs(UnmanagedType.U1)]
        public static extern bool SendTrash(nint receiver, nint selector, nint url, nint resultingUrl, out nint error);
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
            Process.Start(new ProcessStartInfo(OperatingSystem.IsWindows() ? "explorer.exe" : OperatingSystem.IsMacOS() ? "open" : "xdg-open")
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
