using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Scenes;

namespace Crucible.Editor;

/// <summary>
/// Files in the Assets folder written as undo steps: the editor's own, and
/// extensions' (EditorAssets.Write, Delete; ADR 0117, 0123); and files and
/// folders renamed and deleted from the Assets panel (ADR 0071).
/// </summary>
internal sealed partial class Shell
{
    // A file in the Assets folder written or deleted (null), and back on undo.
    private sealed class AssetFileEdit(Shell shell, string title, string path, byte[]? before, byte[]? after) : UndoStep(title)
    {
        public AssetFileEdit(Shell shell, string title, string path, string? before, string? after)
            : this(shell, title, path, Bytes(before), Bytes(after))
        {
        }

        public override bool ChangesScene => false;

        private byte[]? _before = before;
        private byte[]? _after = after;

        public override void Undo(World world) => Write(shell, path, _before);

        public override void Redo(World world) => Write(shell, path, _after);

        internal override void ChangeSortingLayers(SortingLayerRewrite rewrite)
        {
            if (HoldsSortingLayers(path))
            {
                _before = rewrite.InKept((this, "before"), _before);
                _after = rewrite.InKept((this, "after"), _after);
            }
        }

        public static bool Write(Shell shell, string path, string? text) => Write(shell, path, Bytes(text));

        public static bool Write(Shell shell, string path, byte[]? contents)
        {
            if (shell.Project is not { } project || !shell.CanChange(path))
            {
                return false;
            }
            string file = project.FileOf(path);
            try
            {
                if (contents is null)
                {
                    File.Delete(file);
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    File.WriteAllBytes(file, contents);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                shell.Log($"Can't {(contents is null ? "delete" : "save")} {path}: {exception.Message}");
                return false;
            }
            shell.RefreshAssets();
            return true;
        }

        // As File.WriteAllText writes it: UTF-8, no byte order mark.
        private static byte[]? Bytes(string? text) => text is null ? null : System.Text.Encoding.UTF8.GetBytes(text);
    }

    // Whether a file's a scene or a prefab, which say which layer things are on (ADR 0186).
    private static bool HoldsSortingLayers(string path) =>
        path.EndsWith(Scene.Extension, StringComparison.OrdinalIgnoreCase) || path.EndsWith(Prefab.Extension, StringComparison.OrdinalIgnoreCase);

    private const string NameRule = "A name can't be empty, start with '.', or contain / \\ : * ? \" < > |";

    /// <summary>
    /// Deletes a file (with its sidecar) or a folder under Assets at once
    /// (ADR 0071): one undo step that keeps every file's bytes, so undoing
    /// writes them all back, GUIDs included. False if it can't be.
    /// </summary>
    internal bool DeleteAssetFile(string path)
    {
        if (Project is not { } project || AssetPaths.WithinRoot(path).Length == 0 || !CanChange(path))
        {
            return false;
        }
        string full = Path.GetFullPath(project.FileOf(path));
        if (!File.Exists(full) && !Directory.Exists(full))
        {
            return false;
        }
        AssetDelete step;
        try
        {
            step = new AssetDelete(this, path, full);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log($"Can't delete {path}: {exception.Message}");
            return false;
        }
        if (!step.Delete())
        {
            return false;
        }
        History.Push(step);
        Status(step.IsFolder
            ? $"Deleted {path} ({step.FileCount} {(step.FileCount == 1 ? "file" : "files")}): Ctrl+Z brings it back"
            : $"Deleted {path}: Ctrl+Z brings it back");
        return true;
    }

    // Whether a file or folder can have a name (NameRule).
    private static bool IsName(string name) =>
        name.Length > 0 && name[0] != '.' && name.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) < 0 && !name.Any(char.IsControl);

    /// <summary>
    /// Renames a file (its sidecar with it, so its asset ID stays) or a
    /// folder under Assets (ADR 0071), as one undo step; the open scene's
    /// path follows. A file keeps its extension. False, saying why in the
    /// status bar, if it can't be.
    /// </summary>
    internal bool RenameAssetFile(string path, string name)
    {
        if (Project is not { } project || AssetPaths.WithinRoot(path).Length == 0)
        {
            return false;
        }
        string old = Path.GetFileName(path);
        name = name.Trim();
        if (name == old)
        {
            return true;
        }
        if (!IsName(name))
        {
            Status(NameRule);
            return false;
        }
        if (!CanChange(path))
        {
            return false;
        }
        string full = Path.GetFullPath(project.FileOf(path));
        bool folder = Directory.Exists(full);
        if (!folder && !File.Exists(full))
        {
            return false;
        }
        string extension = Path.GetExtension(old);
        if (!folder && !string.Equals(Path.GetExtension(name), extension, StringComparison.OrdinalIgnoreCase))
        {
            Status(extension.Length > 0 ? $"Keep the {extension} extension" : "Keep it without an extension");
            return false;
        }
        string to = AssetPaths.Join(AssetPaths.FolderOf(path), name);
        string toFull = Path.GetFullPath(project.FileOf(to));
        // Only the case changing is the same file on Windows; anything else there is a clash.
        if (!string.Equals(name, old, StringComparison.OrdinalIgnoreCase) && (File.Exists(toFull) || Directory.Exists(toFull)))
        {
            Status($"{name} exists already: pick another name");
            return false;
        }
        AssetMove step = new(this, $"Rename {old} to {name}", full, toFull);
        if (!step.Move(full, toFull))
        {
            return false;
        }
        History.Push(step);
        return true;
    }

    /// <summary>
    /// The path in a folder under Assets for a suggested name, numbered if
    /// it's taken ("New Folder 2").
    /// </summary>
    internal string FreeAssetPath(string folder, string name) =>
        Project is { } project ? FreePath(project, folder, name) : AssetPaths.Join(folder, name);

    /// <summary>
    /// Why something new in a folder can't have a file name; null if it can.
    /// <paramref name="extension"/> is its file's, empty for a folder.
    /// </summary>
    internal string? NewNameProblem(string folder, string name, string extension)
    {
        if (!IsName(name))
        {
            return NameRule;
        }
        string file = name + extension;
        return Project is { } project && project.FileOf(AssetPaths.Join(folder, file)) is { } full && (File.Exists(full) || Directory.Exists(full))
            ? $"{file} exists already: pick another name"
            : null;
    }

    /// <summary>
    /// Makes a folder at a path under Assets, as an undo step (ADR 0071);
    /// its path, or null if it can't be made.
    /// </summary>
    internal string? CreateAssetFolder(string path)
    {
        if (Project is not { } project || !CanChange(AssetPaths.FolderOf(path)))
        {
            return null;
        }
        string full = Path.GetFullPath(project.FileOf(path));
        try
        {
            Directory.CreateDirectory(full);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log($"Can't make {path}: {exception.Message}");
            return null;
        }
        History.Push(new AssetFolderCreate(this, path, full));
        RefreshAssets();
        return path;
    }

    // A folder made, and removed on undo (it's empty again by then: later steps undo first).
    private sealed class AssetFolderCreate(Shell shell, string path, string full) : UndoStep("Create Folder")
    {
        public override bool ChangesScene => false;

        public override void Undo(World world)
        {
            try
            {
                Directory.Delete(full);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                shell.Log($"Can't remove {path}: {exception.Message}");
            }
            shell.RefreshAssets();
        }

        public override void Redo(World world)
        {
            Directory.CreateDirectory(full);
            shell.RefreshAssets();
        }
    }

    // A file or folder moved, its sidecar and the open scene's path with it;
    // logged and false if it can't be.
    private bool MoveAssetFile(string from, string to)
    {
        try
        {
            if (Directory.Exists(from))
            {
                // Through a passing name when only the case changes, which
                // Windows would otherwise call the same folder.
                if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
                {
                    string passing = to + ".tmp-rename";
                    Directory.Move(from, passing);
                    from = passing;
                }
                Directory.Move(from, to);
            }
            else
            {
                File.Move(from, to);
                if (File.Exists(from + Sidecar.Extension))
                {
                    File.Move(from + Sidecar.Extension, to + Sidecar.Extension);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log($"Can't rename {Project?.AssetPathOf(from) ?? from}: {exception.Message}");
            return false;
        }
        if (ScenePath is { } scene && (string.Equals(scene, from, StringComparison.Ordinal) ||
                                       scene.StartsWith(from + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
        {
            ScenePath = to + scene[from.Length..];
            UpdateTitle();
        }
        RefreshAssets();
        return true;
    }

    // A file or folder renamed, and back on undo (full paths).
    private sealed class AssetMove(Shell shell, string title, string from, string to) : UndoStep(title)
    {
        public override bool ChangesScene => false;

        public bool Move(string a, string b) => shell.MoveAssetFile(a, b);

        public override void Undo(World world) => Move(to, from);

        public override void Redo(World world) => Move(from, to);
    }

    // A file (and its sidecar) or a folder deleted, every file's bytes kept
    // to write back on undo.
    private sealed class AssetDelete : UndoStep
    {
        private readonly Shell _shell;
        private readonly string _path;
        private readonly string _full;
        private readonly List<string> _folders = [];
        private readonly List<(string File, byte[] Bytes)> _files = [];

        public AssetDelete(Shell shell, string path, string full) : base("Delete " + Path.GetFileName(path))
        {
            _shell = shell;
            _path = path;
            _full = full;
            IsFolder = Directory.Exists(full);
            if (IsFolder)
            {
                _folders.Add(full);
                _folders.AddRange(Directory.EnumerateDirectories(full, "*", SearchOption.AllDirectories));
                foreach (string file in Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories))
                {
                    _files.Add((file, File.ReadAllBytes(file)));
                }
            }
            else
            {
                _files.Add((full, File.ReadAllBytes(full)));
                if (File.Exists(full + Sidecar.Extension))
                {
                    _files.Add((full + Sidecar.Extension, File.ReadAllBytes(full + Sidecar.Extension)));
                }
            }
        }

        public bool IsFolder { get; }

        // The files the panel would show: sidecars aren't counted.
        public int FileCount => _files.Count(entry => !entry.File.EndsWith(Sidecar.Extension, StringComparison.Ordinal));

        public override bool ChangesScene => false;

        internal override void ChangeSortingLayers(SortingLayerRewrite rewrite)
        {
            for (int i = 0; i < _files.Count; ++i)
            {
                if (HoldsSortingLayers(_files[i].File))
                {
                    _files[i] = (_files[i].File, rewrite.InKept((this, i), _files[i].Bytes)!);
                }
            }
        }

        public override void Undo(World world) => Restore();

        public override void Redo(World world) => Delete();

        public bool Delete()
        {
            try
            {
                if (IsFolder)
                {
                    Directory.Delete(_full, recursive: true);
                }
                else
                {
                    foreach ((string file, _) in _files)
                    {
                        File.Delete(file);
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _shell.Log($"Can't delete {_path}: {exception.Message}");
                _shell.RefreshAssets();
                return false;
            }
            _shell.RefreshAssets();
            return true;
        }

        private void Restore()
        {
            try
            {
                foreach (string folder in _folders)
                {
                    Directory.CreateDirectory(folder);
                }
                foreach ((string file, byte[] bytes) in _files)
                {
                    File.WriteAllBytes(file, bytes);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _shell.Log($"Can't write {_path} back: {exception.Message}");
            }
            _shell.RefreshAssets();
        }
    }


    // An entity and everything under it.
    private List<Entity> SubtreeOf(Entity root)
    {
        List<Entity> found = [];
        Stack<Entity> pending = new([root]);
        while (pending.Count > 0)
        {
            Entity entity = pending.Pop();
            found.Add(entity);
            foreach (Entity child in SceneIds.ChildrenOf(World, entity))
            {
                pending.Push(child);
            }
        }
        return found;
    }
}
