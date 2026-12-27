using System.Drawing;
using System.Numerics;
using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Assets.Importers;
using Crucible.Ecs;
using Crucible.Platform;
using Crucible.Render;
using Crucible.Scenes;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>What an asset drag carries (ADR 0071): the asset, and its path under Assets.</summary>
public sealed record AssetDrag(AssetId Id, string Path);

/// <summary>What a folder drag carries: its path under Assets (the Build Settings window's include list takes it).</summary>
public sealed record FolderDrag(string Path);

/// <summary>Hierarchy rows being dragged (ADR 0150): dropped in Assets, each becomes a prefab.</summary>
internal sealed record EntityDrag(IReadOnlyList<Entity> Entities);

/// <summary>
/// The project's assets (ADR 0071): the folders of Assets, and of each
/// plugin's (ADR 0118), on the left, the
/// chosen folder's subfolders and files as <see cref="AssetTile"/>s on the
/// right, under a breadcrumb. A tile is selected by a click; a double-click
/// opens a folder or a scene; a drag carries an <see cref="AssetDrag"/> (a
/// model or prefab placed where it's dropped); the right-click menu
/// reimports, renames (F2, in place) and deletes (Delete, an undo step).
/// Read again whenever the shell's assets change.
/// </summary>
public sealed class AssetsPanel : EditorPanel
{
    private const float FolderWidth = 170;

    /// <summary>The tile size's range (ADR 0132): the picture's width and height.</summary>
    public const float MinTileSize = 48, MaxTileSize = 160;

    private readonly Shell _shell;
    private readonly TreeView _folders = new() { Width = FolderWidth };
    private readonly Label _crumb = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Slider _size = new() { Minimum = MinTileSize, Maximum = MaxTileSize, Step = 8, Width = 96, VerticalAlignment = VerticalAlignment.Center };
    private readonly TileGrid _tiles = new();
    private readonly Label _empty = new("No project open");
    // Over the tiles while a drop is over the panel: where it goes (ADR 0150).
    private readonly Label _dropLabel = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly Dictionary<string, ulong> _folderIds = new(StringComparer.Ordinal) { [""] = 1 };
    private readonly Dictionary<ulong, string> _folderPaths = new() { [1] = "" };
    private string _folder = "";
    private bool _stale = true;
    // Tiles whose names are open, nothing made yet; gone when another folder is shown.
    private readonly List<AssetTile> _new = [];
    private bool _refilling;

    internal AssetsPanel(Shell shell) : base("Assets", "Assets")
    {
        _shell = shell;
        _folders.ChildrenOf = FolderChildren;
        _folders.BindRow = row =>
        {
            string path = _folderPaths[row.Node];
            row.Text = RowText(path);
            // A folder's icon, a plugin's root its own (ADR 0133), the game's in a mod project (ADR 0144).
            bool plugin = path.Length > 0 && path[^1] == AssetPaths.PluginSeparator;
            bool game = path == Project.GameRoot && _shell.Project is { IsMod: true };
            row.Icon.IconFont = EditorIcons.Font;
            row.Icon.Glyph = EditorIcons.Glyph(game ? "gamepad-2" : plugin ? "puzzle" : "folder");
            row.Icon.ToolTip = game ? "The game's assets, read-only: Replace in Mod to change one" : plugin ? "A plugin's assets" : "";
        };
        _folders.SetExpanded(1, true);
        // A folder's menu, and F2 and Delete, on its row too; empty space's is the shown folder's.
        _folders.ContextRequested += (_, node, at) => ShowFolderMenu(node is { } row ? _folderPaths[row] : _folder, at, _folders);
        _folders.Renamed += (_, node, text) => RenameFolder(_folderPaths[node], text);
        _folders.KeyDown += (_, e) =>
        {
            if (e.Modifiers == KeyModifiers.None && _folders.SelectedNode is { } node && Root?.FocusedElement is not TextField &&
                _folderPaths[node] is { } path && (e.Keycode == Keycode.F2 || e.Keycode == Keycode.Delete))
            {
                e.Handled = true;
                if (CanRenameOrDelete(path) && CanMove(path) && _shell.CanChange(path))
                {
                    if (e.Keycode == Keycode.F2)
                    {
                        _folders.BeginRename(node);
                    }
                    else
                    {
                        _shell.DeleteAssetFile(path);
                    }
                }
            }
        };
        _folders.SelectionChanged += tree =>
        {
            if (tree.SelectedNode is { } node && _folderPaths.TryGetValue(node, out string? folder) && folder != _folder)
            {
                ShowFolder(folder);
            }
        };
        _crumb.Classes.Add("asset-crumb");
        _empty.Classes.Add("placeholder");
        _size.Value = shell.Settings.AssetTileSize;
        _size.Classes.Add("tile-size");
        _size.ToolTip = "Tile size";
        _size.ValueChanged += slider => TileSize = slider.Value;
        DockPanel bar = new();
        DockPanel.SetDock(_size, Dock.Right);
        bar.Add(_size);
        bar.Add(_crumb);
        DockPanel right = new();
        DockPanel.SetDock(bar, Dock.Top);
        right.Add(bar);
        ScrollView scroll = new() { Content = _tiles, Padding = new Thickness(6) };
        scroll.PointerDown += (_, e) =>
        {
            if (e.Button == PointerButton.Right && !e.Handled)
            {
                e.Handled = true;
                ShowFolderMenu(_folder, e.Position, scroll);
            }
        };
        AnchorPanel.SetAnchors(scroll, Anchors.Fill);
        _dropLabel.Classes.Add("drop-label");
        AnchorPanel.SetAnchors(_dropLabel, Anchors.At(new Vector2(0.5f, 1), new Vector2(0, -10)));
        AnchorPanel over = new();
        over.Add(scroll);
        over.Add(_dropLabel);
        right.Add(over);
        DockPanel page = new();
        DockPanel.SetDock(_folders, Dock.Left);
        page.Add(_folders);
        page.Add(right);
        AddChild(page);
        AllowDrop = true;
    }

    // Files from other programs (ADR 0115), and Hierarchy rows to make
    // prefabs of (ADR 0150): into the folder shown, which a label over the
    // tiles names while they're over it.
    protected override void OnDragOver(DragEvent e)
    {
        if (e.Payload is FileDrag files)
        {
            files.Folder = _folder;
        }
        else if (e.Payload is not EntityDrag || !CanMakeIn(_shell, _folder))
        {
            return;
        }
        e.Accepted = true;
        if (!CanMakeIn(_shell, _folder))
        {
            return; // the note beside the pointer says why
        }
        Classes.Add("drop-over");
        _dropLabel.Text = $"Add to {DisplayPath(_folder)}";
        _dropLabel.Visibility = Visibility.Visible;
    }

    protected override void OnDragLeave(DragEvent e) => EndDrop();

    protected override void OnDrop(DragEvent e)
    {
        EndDrop();
        if (e.Payload is EntityDrag drag)
        {
            _shell.CreatePrefabs(drag.Entities, _folder);
        }
    }

    private void EndDrop()
    {
        Classes.Remove("drop-over");
        _dropLabel.Visibility = Visibility.Collapsed;
    }

    /// <summary>The label while a drop is over the panel: "Add to Assets/Models"; collapsed otherwise.</summary>
    internal Label DropLabel => _dropLabel;

    // A folder as the label says it: "Assets/Models", "Dialogue/Icons".
    private static string DisplayPath(string folder)
    {
        string within = AssetPaths.WithinRoot(folder);
        string root = AssetPaths.PluginOf(folder) ?? "Assets";
        return within.Length == 0 ? root : root + "/" + within;
    }

    /// <summary>
    /// The tiles' size (ADR 0132), <see cref="MinTileSize"/> to
    /// <see cref="MaxTileSize"/>: its pictures' width and height, kept in the
    /// person's editor settings.
    /// </summary>
    public float TileSize
    {
        get => _shell.Settings.AssetTileSize;
        set
        {
            float size = Math.Clamp(MathF.Round(value), MinTileSize, MaxTileSize);
            if (size == _shell.Settings.AssetTileSize)
            {
                return;
            }
            _shell.Settings.AssetTileSize = size;
            _size.Value = size;
            foreach (AssetTile tile in Tiles)
            {
                tile.Resize(size);
            }
            _shell.SaveSettings();
        }
    }

    /// <summary>The folder shown, as a path under Assets ("" for Assets itself, "Models"; "Dialogue:", "Dialogue:Icons" in a plugin's).</summary>
    public string Folder => _folder;

    /// <summary>The selected tile's asset, if it's one the database knows.</summary>
    public AssetEntry? SelectedAsset => _tiles.Children.OfType<AssetTile>().FirstOrDefault(tile => tile.IsSelected)?.Asset;

    public IReadOnlyList<AssetTile> Tiles => [.. _tiles.Children.OfType<AssetTile>()];

    public TreeView Folders => _folders;

    /// <summary>The tree's roots, as paths: "" for Assets, "Dialogue:" for a plugin's.</summary>
    internal IReadOnlyList<string> RootFolders => [.. FolderChildren(null).Select(id => _folderPaths[id])];

    internal Shell Shell => _shell;

    protected override void OnAttached(UIRoot root)
    {
        _shell.AssetsChanged += Invalidate;
        _stale = true;
    }

    protected override void OnDetached(UIRoot root) => _shell.AssetsChanged -= Invalidate;

    private void Invalidate() => _stale = true;

    /// <summary>Each frame: read again if the assets changed.</summary>
    internal void Update()
    {
        // Not while a name is being typed: it would go with its tile or row.
        if (!_stale || Editing())
        {
            return;
        }
        _stale = false;
        string? keep = _tiles.Children.OfType<AssetTile>().FirstOrDefault(tile => tile.IsSelected)?.Path;
        if (_shell.Project is null || !Directory.Exists(_shell.Project.FileOf(_folder)) || !Visible(_shell, _folder))
        {
            _folder = "";
        }
        _folders.Refresh();
        _folders.SelectedNode = FolderId(_folder);
        ShowFolder(_folder, keep);
    }

    // Whether a name field in the panel (a tile's or a tree row's) has focus.
    private bool Editing()
    {
        for (UIElement? element = Root?.FocusedElement as TextField; element is not null; element = element.Parent)
        {
            if (element == this)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Shows a folder's contents (a path under Assets), selecting <paramref name="select"/> if it's there.</summary>
    public void ShowFolder(string folder, string? select = null)
    {
        _folder = folder;
        string within = AssetPaths.WithinRoot(folder);
        string root = AssetPaths.PluginOf(folder) ?? "Assets";
        _crumb.Text = within.Length == 0 ? root : root + " / " + within.Replace("/", " / ", StringComparison.Ordinal);
        _new.RemoveAll(tile => tile.New!.Folder != folder || tile.New.Project != _shell.Project);
        // A name open in one of them loses the focus here, which isn't clicking away from it.
        _refilling = true;
        _tiles.Clear();
        _refilling = false;
        if (_shell.Project is not { } project)
        {
            _tiles.Add(_empty);
            return;
        }
        string full = project.FileOf(folder);
        if (!Directory.Exists(full))
        {
            return;
        }
        List<AssetTile> folders = [.. _new.Where(tile => tile.IsFolder)], files = [.. _new.Where(tile => !tile.IsFolder)];
        folders.AddRange(Directory.EnumerateDirectories(full).Where(Visible)
            .Select(directory => Join(folder, Path.GetFileName(directory))).Where(path => Visible(_shell, path))
            .Select(path => new AssetTile(this, path, null, isFolder: true)));
        foreach (string file in Directory.EnumerateFiles(full).Where(file => Visible(file) && Visible(_shell, folder, files: true)))
        {
            if (!file.EndsWith(Sidecar.Extension, StringComparison.Ordinal))
            {
                string path = Join(folder, Path.GetFileName(file));
                files.Add(new AssetTile(this, path, _shell.Database?.Find(path), isFolder: false));
            }
        }
        foreach (AssetTile tile in folders.OrderBy(tile => tile.Path, StringComparer.Ordinal)
                     .Concat(files.OrderBy(tile => tile.Path, StringComparer.Ordinal)))
        {
            tile.IsSelected = tile.Path == select;
            _tiles.Add(tile);
        }
        _folders.SelectedNode = FolderId(folder);
    }

    internal void Select(AssetTile tile)
    {
        foreach (AssetTile other in _tiles.Children.OfType<AssetTile>())
        {
            other.IsSelected = other == tile;
        }
        AssetEntry? asset = tile.Asset;
        _shell.InspectedAsset = asset?.Id ?? AssetId.None;
        _shell.Status(tile.IsFolder ? tile.Path
            : asset is null ? $"{tile.Path} (not an asset)"
            : $"{tile.Path} — {(asset.Importer.Length > 0 ? asset.Importer : "no importer")}" +
              (_shell.Database?.ImportedFile(asset.Id) is null && asset.Importer.Length > 0 ? ", not imported" : ""));
    }

    internal void Open(AssetTile tile)
    {
        if (tile.IsFolder)
        {
            ExpandTo(tile.Path);
            ShowFolder(tile.Path);
        }
        else if (tile.Path.EndsWith(Scene.Extension, StringComparison.OrdinalIgnoreCase) && _shell.Project is { } project)
        {
            string file = project.FileOf(tile.Path);
            _shell.ConfirmDiscard("opening another scene", () => _shell.OpenScene(file));
        }
        else if (tile.Asset is { } asset)
        {
            // Its editor (ADR 0120): the one there is, the one always chosen, else asked.
            _shell.OpenAsset(asset);
        }
    }

    internal ContextMenu ShowMenu(AssetTile tile, Vector2 at)
    {
        ContextMenu menu = new();
        if (tile.IsFolder || tile.Path.EndsWith(Scene.Extension, StringComparison.OrdinalIgnoreCase))
        {
            menu.Add("Open", () => Open(tile));
        }
        // Its editors (ADR 0120): "Open in …", or Open With.
        if (tile.Asset is { } editable)
        {
            _shell.AddOpenItems(menu, editable);
        }
        // Outside the editor (ADR 0173), for an asset with a file of its own.
        if (tile is { IsFolder: false, Asset: not null } && _shell.Project?.FileOf(tile.Path) is { } file && File.Exists(file))
        {
            menu.Add("Open in Default App", () => SystemApps.OpenInDefaultApp(file));
            menu.Add("Show in Folder", () => SystemApps.ShowInFolder(file));
        }
        if (_shell.Project?.IsReadOnly(tile.Path) == false)
        {
            bool moves = !tile.IsFolder || CanMove(tile.Path);
            Add("Rename", () => BeginRename(tile), moves).Shortcut = new Shortcut(KeyModifiers.None, Keycode.F2);
            Add("Delete", () => Delete(tile), moves).Shortcut = new Shortcut(KeyModifiers.None, Keycode.Delete);
            MenuItem Add(string title, Action clicked, bool enabled) => Enable(menu.Add(title, clicked), enabled);
        }
        // A game's asset in a mod project (ADR 0144): the mod's own copy, replacing it.
        if (tile.Asset is { IsGames: true, Parent.IsNone: true } games && _shell.Database?.Find(games.Id) is { IsGames: true })
        {
            bool text = games.Path.EndsWith(Scene.Extension, StringComparison.OrdinalIgnoreCase) ||
                        games.Path.EndsWith(Prefab.Extension, StringComparison.OrdinalIgnoreCase);
            menu.Add(text ? "Replace in Mod" : "Replace in Mod…", () => _shell.ReplaceInMod(games.Id));
        }
        if (tile.Asset is { Importer.Length: > 0 } asset)
        {
            menu.Add("Reimport", () => _shell.ReimportImportedFirst(asset.Id));
            // Its settings in the inspector (ADR 0087).
            if (_shell.Database?.SettingsOf(asset.Id) is not null)
            {
                menu.Add("Import Settings…", () => Select(tile));
            }
        }
        // A material shader's Create Material (ADR 0170), beside it.
        if (tile.Asset is { } shaderAsset && _shell.Project?.IsReadOnly(AssetPaths.FolderOf(tile.Path)) == false)
        {
            _shell.AddCreateMaterialItem(menu, shaderAsset,
                (shader, type) => NewMaterial(AssetPaths.FolderOf(tile.Path), shader, type));
        }
        // Extensions' items for it (ADR 0156): the Physics plugin's Generate Collision.
        if (tile.Asset is { } extended)
        {
            _shell.AddAssetMenuItems(menu, extended);
        }
        // New assets beside it, or in it if it's a folder.
        string folder = tile.IsFolder ? tile.Path : AssetPaths.FolderOf(tile.Path);
        menu.Add(Enable(new MenuItem("Create") { Submenu = CreateMenu(folder, tile.IsFolder ? null : tile.Asset) }, CanMakeIn(_shell, folder)));
        menu.Add("Refresh", () => _shell.RefreshImportedFirst());
        menu.Open(tile, at);
        return menu;
    }

    // Create's submenu: a folder, an animation state machine (ADR 0165), then extensions' assets (ADR 0123, 0139:
    // the Chains plugin's Chain, the Tilemaps plugin's Tileset…).
    private Menu CreateMenu(string folder, AssetEntry? beside)
    {
        Menu create = new();
        if (_shell.Project?.IsReadOnly(folder) == false)
        {
            create.Add("Folder", () => NewFolder(folder));
            create.Add("Scene", () => NewScene(folder));
            create.Add("Animation State Machine", () =>
                NameNew(folder, "New Animation State Machine", AnimationStateMachineImporter.FileExtension, path => _shell.CreateAnimationStateMachine(path)));
            create.Add("UI Layout", () => NameNew(folder, "New UI Layout", UILayoutImporter.FileExtension, path => _shell.CreateUILayout(path)));
            create.Add("UI Theme", () => NameNew(folder, "New UI Theme", StyleImporter.FileExtension, path => _shell.CreateUITheme(path)));
            create.Add("Shader", () => NewShader(folder));
            create.Add(new MenuItem("Material") { Submenu = _shell.MaterialCreateMenu((shader, type) => NewMaterial(folder, shader, type)) });
        }
        _shell.AddAssetCreateItems(create, folder, beside, (file, make) =>
            NameNew(folder, Path.GetFileNameWithoutExtension(file), Path.GetExtension(file), make));
        return create;
    }

    /// <summary>
    /// A folder's menu: its row in the tree, or the empty space by the tiles
    /// (the folder shown). Rename and Delete unless it's a root (Assets, a
    /// plugin's, the game's), then Create and Refresh.
    /// </summary>
    internal ContextMenu ShowFolderMenu(string folder, Vector2 at, UIElement target)
    {
        ContextMenu menu = new();
        if (CanRenameOrDelete(folder) && _shell.Project?.IsReadOnly(folder) == false)
        {
            if (target == _folders)
            {
                Enable(menu.Add("Rename", () => _folders.BeginRename(FolderId(folder))), CanMove(folder)).Shortcut = new Shortcut(KeyModifiers.None, Keycode.F2);
                Enable(menu.Add("Delete", () => _shell.DeleteAssetFile(folder)), CanMove(folder)).Shortcut = new Shortcut(KeyModifiers.None, Keycode.Delete);
            }
        }
        menu.Add(Enable(new MenuItem("Create") { Submenu = CreateMenu(folder, null) }, CanMakeIn(_shell, folder)));
        menu.Add("Refresh", () => _shell.RefreshImportedFirst());
        menu.Open(target, at);
        return menu;
    }

    private static MenuItem Enable(MenuItem item, bool enabled)
    {
        item.State = enabled ? item.State & ~UIState.Disabled : item.State | UIState.Disabled;
        return item;
    }

    // Whether a folder can be renamed or deleted: not one a plugin shares, or
    // that holds one, unless all of the plugin shows (ADR 0190). Its manifest
    // names it, and what's hidden in it would go too.
    private bool CanMove(string folder)
    {
        if (PartlyShown(_shell, folder) is not { } plugin)
        {
            return true;
        }
        plugin.Shares(AssetPaths.WithinRoot(folder), out bool holds);
        return !holds;
    }

    // The plugin a path is in, if only what it shares shows (ADR 0190).
    private static Plugin? PartlyShown(Shell shell, string path) =>
        AssetPaths.PluginOf(path) is { } name && shell.Project?.PluginNamed(name) is { IsGames: false } plugin && !shell.ShowsAll(plugin)
            ? plugin : null;

    /// <summary>
    /// Whether the panel shows a folder (ADR 0190), or with <paramref name="files"/>
    /// the files in it. A plugin's shows if it's one the plugin shares, or in
    /// one, or, without its files, holds one that's there; or if Show in
    /// Assets is ticked.
    /// </summary>
    internal static bool Visible(Shell shell, string folder, bool files = false)
    {
        if (PartlyShown(shell, folder) is not { } plugin)
        {
            return true;
        }
        string within = AssetPaths.WithinRoot(folder);
        return plugin.Shares(within, out bool holds) ||
               holds && !files && plugin.Manifest.SharedAssets.Any(shared =>
                   (within.Length == 0 || shared.Replace('\\', '/').Trim('/').StartsWith(within + "/", StringComparison.Ordinal)) &&
                   Shell.IsFolderIn(plugin.AssetsFolder, shared));
    }

    /// <summary>Whether something can be made in a folder: what's made there shows (ADR 0190).</summary>
    internal static bool CanMakeIn(Shell shell, string folder) => Visible(shell, folder, files: true);

    // A root (Assets, a plugin's, the game's) stays as it is.
    private static bool CanRenameOrDelete(string folder) => AssetPaths.WithinRoot(folder).Length > 0;

    internal void NewFolder(string folder) =>
        NameNew(folder, "New Folder", "", path => _shell.CreateAssetFolder(path), isFolder: true);

    // It isn't opened, so the scene being edited stays (double-click opens it).
    internal void NewScene(string folder) =>
        NameNew(folder, "New Scene", Scene.Extension, path => _shell.CreateScene(path));

    /// <summary>A new material of a shader's type (ADR 0170).</summary>
    internal void NewMaterial(string folder, AssetId shader, string type) =>
        NameNew(folder, "New Material", MaterialImporter.FileExtension, path => _shell.CreateMaterial(path, shader, type));

    internal void NewShader(string folder) =>
        NameNew(folder, "New Shader", ".slang", path => _shell.CreateShader(path), problem: Shell.ShaderNameProblem);

    /// <summary>
    /// Something new in a folder, named before it's made: a tile with its
    /// name open, the file's extension left out. Enter, or clicking
    /// elsewhere, makes it; a name it can't have stays open, the status bar
    /// saying why; Escape makes nothing.
    /// </summary>
    internal void NameNew(string folder, string name, string extension, Action<string> create, bool isFolder = false,
        Func<string, string?>? problem = null)
    {
        string path = _shell.FreeAssetPath(folder, name + extension);
        if (_shell.Project is not { } project || !_shell.CanWriteExtensionFile(path)) // which says why
        {
            return;
        }
        NewAsset made = new(project, folder, extension, isFolder ? "" : _shell.Database?.ImporterNameFor(path) ?? "", create, problem);
        AssetTile tile = new(this, path, null, isFolder, made);
        _new.Add(tile);
        ExpandTo(folder);
        ShowFolder(folder, path);
        tile.BeginRename();
    }

    /// <summary>
    /// A new tile's name kept: makes it, shown and selected. False, saying
    /// why in the status bar, if it can't have the name.
    /// </summary>
    internal bool Create(AssetTile tile, NewAsset made, string name)
    {
        if (_refilling || !_new.Contains(tile))
        {
            return false; // taken off the panel to be put back, or gone with its folder
        }
        name = name.Trim();
        if (made.Extension.Length > 0 && name.EndsWith(made.Extension, StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^made.Extension.Length];
        }
        if ((_shell.NewNameProblem(made.Folder, name, made.Extension) ?? made.Problem?.Invoke(name)) is { } problem)
        {
            _shell.Status(problem);
            return false;
        }
        _new.Remove(tile);
        string path = Join(made.Folder, name + made.Extension);
        made.Create(path);
        bool focused = Editing(); // Enter, and nothing it opened took the focus
        ShowFolder(made.Folder, path);
        if (focused)
        {
            _tiles.Children.OfType<AssetTile>().FirstOrDefault(other => other.IsSelected)?.Focus();
        }
        return true;
    }

    /// <summary>A new tile's name given up: nothing is made.</summary>
    internal void Cancel(AssetTile tile)
    {
        if (!_refilling && _new.Remove(tile))
        {
            ShowFolder(_folder);
            Focus();
        }
    }

    // A folder's row renamed: the folder shown follows if it was in it.
    private void RenameFolder(string path, string name)
    {
        if (!_shell.RenameAssetFile(path, name))
        {
            return;
        }
        string renamed = Join(AssetPaths.FolderOf(path), name.Trim());
        if (_folder == path || _folder.StartsWith(path + "/", StringComparison.Ordinal))
        {
            _folder = renamed + _folder[path.Length..];
        }
        ExpandTo(_folder);
        _folders.SelectedNode = FolderId(_folder);
    }

    /// <summary>Turns the tile's name into a text field (F2), if it can be changed; Enter renames it.</summary>
    internal void BeginRename(AssetTile tile)
    {
        if ((!tile.IsFolder || CanMove(tile.Path)) && _shell.CanChange(tile.Path))
        {
            tile.BeginRename();
        }
    }

    // The tile's name field kept a new name.
    internal void Renamed(AssetTile tile, string name)
    {
        if (!_shell.RenameAssetFile(tile.Path, name))
        {
            return;
        }
        string renamed = Join(AssetPaths.FolderOf(tile.Path), name.Trim());
        ShowFolder(_folder, renamed);
        _tiles.Children.OfType<AssetTile>().FirstOrDefault(other => other.IsSelected)?.Focus();
    }

    /// <summary>Deletes the tile's file or folder (Delete), as an undo step.</summary>
    internal void Delete(AssetTile tile)
    {
        if (!tile.IsFolder || CanMove(tile.Path))
        {
            _shell.DeleteAssetFile(tile.Path);
        }
    }

    private void ExpandTo(string folder)
    {
        string path = AssetPaths.RootOf(folder);
        _folders.SetExpanded(FolderId(path), true);
        foreach (string part in AssetPaths.WithinRoot(folder).Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            path = Join(path, part);
            _folders.SetExpanded(FolderId(path), true);
        }
    }

    private IReadOnlyList<ulong> FolderChildren(ulong? node)
    {
        if (node is null)
        {
            // Assets, the game's in a mod project (ADR 0144), then each plugin's
            // that shows: ticked in the Plugins window, or sharing folders (ADR 0190).
            return _shell.Project is not { } open ? []
                : [1, .. open.IsMod ? [FolderId(Project.GameRoot)] : Array.Empty<ulong>(),
                    .. open.Plugins.Where(plugin => !plugin.IsGames && Directory.Exists(plugin.AssetsFolder) &&
                                                   Visible(_shell, plugin.AssetRoot))
                        .Select(plugin => FolderId(plugin.AssetRoot))];
        }
        if (_shell.Project is not { } project || !_folderPaths.TryGetValue(node.Value, out string? folder))
        {
            return [];
        }
        string full = project.FileOf(folder);
        return Directory.Exists(full)
            ? [.. Directory.EnumerateDirectories(full).Where(Visible).Order(StringComparer.Ordinal)
                .Select(directory => Join(folder, Path.GetFileName(directory))).Where(path => Visible(_shell, path)).Select(FolderId)]
            : [];
    }

    // Folders keep their node key while the panel lives, so expansion survives refreshes.
    private ulong FolderId(string folder)
    {
        if (!_folderIds.TryGetValue(folder, out ulong id))
        {
            id = (ulong)_folderIds.Count + 1;
            _folderIds[folder] = id;
            _folderPaths[id] = folder;
        }
        return id;
    }

    private static string Join(string folder, string name) => AssetPaths.Join(folder, name);

    // A folder's row: "Assets", a plugin's name, or the folder's own name.
    private static string RowText(string folder) =>
        folder.Length == 0 ? "Assets"
        : AssetPaths.WithinRoot(folder).Length == 0 ? AssetPaths.PluginOf(folder)!
        : Path.GetFileName(AssetPaths.WithinRoot(folder));

    internal static bool Visible(string path)
    {
        string name = Path.GetFileName(path);
        return !name.StartsWith('.') && !name.Contains(".tmp-", StringComparison.Ordinal);
    }

    // Tiles in rows as wide as there's room for.
    private sealed class TileGrid : UIElement
    {
        private const float Gap = 6;

        public void Add(UIElement tile) => AddChild(tile);

        public void Clear() => ClearChildren();

        protected override Vector2 MeasureCore(Vector2 available)
        {
            float width = float.IsFinite(available.X) ? available.X : 600;
            float x = 0, y = 0, row = 0, widest = 0;
            foreach (UIElement child in Children)
            {
                child.Measure(new Vector2(width, float.PositiveInfinity));
                Vector2 size = child.DesiredSize;
                if (x > 0 && x + size.X > width)
                {
                    x = 0;
                    y += row + Gap;
                    row = 0;
                }
                x += size.X + Gap;
                widest = MathF.Max(widest, x);
                row = MathF.Max(row, size.Y);
            }
            return new Vector2(MathF.Min(widest, width), y + row);
        }

        protected override void ArrangeCore(RectangleF content)
        {
            float x = 0, y = 0, row = 0;
            foreach (UIElement child in Children)
            {
                Vector2 size = child.DesiredSize;
                if (x > 0 && x + size.X > content.Width)
                {
                    x = 0;
                    y += row + Gap;
                    row = 0;
                }
                child.Arrange(new RectangleF(content.X + x, content.Y + y, size.X, size.Y));
                x += size.X + Gap;
                row = MathF.Max(row, size.Y);
            }
        }
    }
}

/// <summary>What a tile whose name is still being typed will make: where, and how.</summary>
internal sealed record NewAsset(Project Project, string Folder, string Extension, string Importer, Action<string> Create,
    Func<string, string?>? Problem);

/// <summary>
/// One folder or file in the <see cref="AssetsPanel"/> (ADR 0071): an icon
/// over its name. A texture shows itself; other kinds a drawn icon. It has
/// the class <c>selected</c> while selected.
/// </summary>
public sealed class AssetTile : UIElement
{
    private const float DragThreshold = 4;

    private readonly AssetsPanel _panel;
    private readonly Picture _picture;
    private readonly StackPanel _body;
    private readonly Label _name;
    private RenameField? _field;
    private Vector2? _pressedAt;
    private bool _selected;

    internal AssetTile(AssetsPanel panel, string path, AssetEntry? asset, bool isFolder, NewAsset? made = null)
    {
        New = made;
        _panel = panel;
        Path = path;
        Asset = asset;
        IsFolder = isFolder;
        IsFocusable = true;
        _picture = new Picture(this);
        _name = new Label(made is null ? System.IO.Path.GetFileName(path) : System.IO.Path.GetFileNameWithoutExtension(path)) { Wrap = true, HorizontalAlignment = HorizontalAlignment.Center };
        _name.Classes.Add("asset-name");
        _body = new StackPanel { Spacing = 4, Width = panel.TileSize + 20 };
        _body.Add(_picture);
        _body.Add(_name);
        AddChild(_body);
        AllowDrop = isFolder && made is null;
    }

    // Files from other programs dropped on a folder go into it (ADR 0115).
    protected override void OnDragOver(DragEvent e)
    {
        if (e.Payload is FileDrag files && IsFolder)
        {
            e.Accepted = true;
            files.Folder = Path;
            Classes.Set("drop-over", AssetsPanel.CanMakeIn(_panel.Shell, Path));
        }
        else if (e.Payload is EntityDrag && IsFolder && AssetsPanel.CanMakeIn(_panel.Shell, Path))
        {
            e.Accepted = true;
            Classes.Add("drop-over");
        }
    }

    protected override void OnDragLeave(DragEvent e) => Classes.Remove("drop-over");

    protected override void OnDrop(DragEvent e)
    {
        Classes.Remove("drop-over");
        if (e.Payload is EntityDrag drag && IsFolder)
        {
            _panel.Shell.CreatePrefabs(drag.Entities, Path);
        }
    }

    /// <summary>Its path under Assets.</summary>
    public string Path { get; }

    /// <summary>The database's entry for it; null for a folder, or a file that isn't an asset.</summary>
    public AssetEntry? Asset { get; }

    public bool IsFolder { get; }

    /// <summary>What it will make, while its name is being typed; null for one that's there.</summary>
    internal NewAsset? New { get; }

    public bool IsSelected
    {
        get => _selected;
        set
        {
            _selected = value;
            Classes.Set("selected", value);
        }
    }

    /// <summary>
    /// Its kind, as its picture shows it: Folder, Model, Prefab, Texture,
    /// Scene, Shader, Font, Style, Material, Sound, AnimationStateMachine, Chain, UILayout, a
    /// plugin importer's name (Tilemap, Tileset), or File.
    /// </summary>
    public string Kind =>
        IsFolder ? "Folder"
        : Path.EndsWith(Prefab.Extension, StringComparison.OrdinalIgnoreCase) ? "Prefab"
        : Path.EndsWith(Scene.Extension, StringComparison.OrdinalIgnoreCase) ? "Scene"
        : (Asset?.Importer ?? New?.Importer) switch
        {
            "Mesh" or "Fbx" => "Model",
            "Texture" or "Shader" or "Font" or "Style" or "Material" or "Sound" or "AnimationStateMachine" or "Chain" or "UILayout" => Asset?.Importer ?? New!.Importer,
            // A plugin's importer with an icon (ADR 0138): Tilemap, Tileset.
            { } importer when ImporterIcons.ContainsKey(importer) => importer,
            _ => "File",
        };

    /// <summary>Its rendered thumbnail (ADR 0132), while it has one.</summary>
    internal Thumbnail? Thumbnail => _picture.Thumbnail;

    /// <summary>Whether its picture is an image (a texture's, a tileset's, or a thumbnail), not its kind's icon.</summary>
    internal bool ShowsImage => _picture.ShowsImage;

    /// <summary>Whether its thumbnail carries its kind's badge.</summary>
    internal bool ShowsBadge => _picture.ShowsBadge;

    /// <summary>Its picture's size.</summary>
    internal float PictureSize => _picture.Width;

    // The panel's tile size changed.
    internal void Resize(float size)
    {
        _picture.Resize(size);
        _body.Width = size + 20;
    }

    /// <summary>Whether dropping it in the scene places an instance (a model or a prefab).</summary>
    public bool CanPlace => Asset is not null && Kind is "Model" or "Prefab";

    protected override void OnPointerDown(PointerEvent e)
    {
        e.Handled = true;
        if (New is not null)
        {
            return; // nothing there yet to select, open, or drag
        }
        if (e.Button == PointerButton.Right)
        {
            _panel.Select(this);
            _panel.ShowMenu(this, e.Position);
            return;
        }
        if (e.Button != PointerButton.Left)
        {
            return;
        }
        _panel.Select(this);
        _pressedAt = e.Position;
        if (e.ClickCount == 2)
        {
            _pressedAt = null;
            _panel.Open(this);
        }
    }

    protected override void OnPointerMove(PointerEvent e)
    {
        if (_pressedAt is not { } from || Vector2.Distance(from, e.Position) < DragThreshold || (Asset is null && !IsFolder) ||
            Root is not { } root)
        {
            return;
        }
        _pressedAt = null;
        Label preview = new(System.IO.Path.GetFileName(Path));
        preview.Classes.Add("drag-preview");
        root.BeginDrag(Asset is not null ? new AssetDrag(Asset.Id, Path) : new FolderDrag(Path), preview);
    }

    protected override void OnPointerUp(PointerEvent e) => _pressedAt = null;

    protected override void OnActivate(UIEvent e)
    {
        e.Handled = true;
        if (New is null)
        {
            _panel.Select(this);
        }
    }

    // F2 and Delete act on the tile, before the scene's commands see them.
    protected override void OnKeyDown(KeyEvent e)
    {
        if (e.Modifiers != KeyModifiers.None || IsRenaming)
        {
            return;
        }
        if (e.Keycode == Keycode.F2)
        {
            e.Handled = true;
            _panel.BeginRename(this);
        }
        else if (e.Keycode == Keycode.Delete)
        {
            e.Handled = true;
            _panel.Delete(this);
        }
    }

    /// <summary>Whether its name is a text field being edited.</summary>
    public bool IsRenaming => _field is { Visibility: Visibility.Visible };

    /// <summary>The name's text field while renaming.</summary>
    internal TextField? NameField => IsRenaming ? _field : null;

    // The name becomes a text field with the name selected, a file's
    // extension left out of the selection (ADR 0071).
    internal void BeginRename()
    {
        if (_field is null)
        {
            _field = new RenameField { HorizontalAlignment = HorizontalAlignment.Stretch };
            _field.Ended += EndRename;
            _body.Add(_field);
        }
        string text = _name.Text;
        _field.Text = text;
        _name.Visibility = Visibility.Collapsed;
        _field.Visibility = Visibility.Visible;
        _field.Focus();
        int stem = IsFolder || New is not null ? text.Length : text.Length - System.IO.Path.GetExtension(text).Length;
        _field.Select(0, stem > 0 ? stem : text.Length);
    }

    private void EndRename(bool keep)
    {
        if (_field is null || !IsRenaming)
        {
            return;
        }
        if (New is { } made)
        {
            if (!keep)
            {
                _panel.Cancel(this);
            }
            else
            {
                _panel.Create(this, made, _field.Text);
            }
            return;
        }
        bool hadFocus = _field.IsFocused;
        string text = _field.Text;
        _field.Visibility = Visibility.Collapsed;
        _name.Visibility = Visibility.Visible;
        if (hadFocus)
        {
            Focus();
        }
        if (keep && text != _name.Text)
        {
            _panel.Renamed(this, text);
        }
    }

    // Enter keeps the name, Escape doesn't (as the Hierarchy's rename), and
    // focus leaving keeps it.
    private sealed class RenameField : TextField
    {
        private const int ScancodeReturn = 40, ScancodeEscape = 41, ScancodeKeypadEnter = 88;

        public event Action<bool>? Ended;

        protected override void OnKeyDown(KeyEvent e)
        {
            int code = e.Scancode;
            base.OnKeyDown(e);
            if (code is ScancodeReturn or ScancodeKeypadEnter or ScancodeEscape)
            {
                e.Handled = true;
                Ended?.Invoke(code != ScancodeEscape);
            }
        }

        protected override void OnLostFocus(UIEvent e)
        {
            base.OnLostFocus(e);
            Ended?.Invoke(true);
        }
    }

    // The picture: a texture's (or a tileset's) own image, a rendered
    // thumbnail (ADR 0132) with its kind's badge, or the kind's icon.
    private sealed class Picture : UIElement
    {
        private readonly AssetTile _tile;
        private readonly UI.Icon _kind;
        private readonly StackPanel _badge;
        private TextureHandle _texture;
        private Thumbnail? _thumbnail;

        public Picture(AssetTile tile)
        {
            _tile = tile;
            HorizontalAlignment = HorizontalAlignment.Center;
            IsHitTestVisible = false;
            _kind = EditorIcons.Icon(IconOf(tile.Kind));
            _kind.Classes.Add("asset-icon");
            AddChild(_kind);
            _badge = new StackPanel { HorizontalAlignment = HorizontalAlignment.End, VerticalAlignment = VerticalAlignment.End };
            _badge.Classes.Add("asset-badge");
            UI.Icon glyph = EditorIcons.Icon(IconOf(tile.Kind));
            glyph.Classes.Add("asset-badge-icon");
            _badge.Add(glyph);
            AddChild(_badge);
            Resize(tile._panel.TileSize);
        }

        public void Resize(float size)
        {
            Width = size;
            Height = size;
            // The kind's icon about half the picture; no smaller than the old drawings read.
            _kind.FontSize = MathF.Round(MathF.Max(size * 0.5f, 24));
            Update();
        }

        public Thumbnail? Thumbnail => _thumbnail;

        public bool ShowsImage => Image.Generation != 0;

        public bool ShowsBadge => _badge.Visibility == Visibility.Visible;

        // The image, if one's ready to draw.
        private TextureHandle Image =>
            _texture.Generation != 0 ? _texture : _thumbnail?.Texture ?? default;

        protected override void OnAttached(UIRoot root)
        {
            Shell shell = _tile._panel.Shell;
            if (_tile.Asset is { } asset && shell.Database is { } database)
            {
                // A tileset shows its sheet; a thumbnail knows for itself whether it's up to date (a prefab isn't imported).
                AssetId? image = database.ImportedFile(asset.Id) is null ? null : _tile.Kind switch
                {
                    "Texture" => asset.Id,
                    "Tileset" => database.ReferencesOf(asset.Id).FirstOrDefault(id => database.Find(id)?.Importer == "Texture"),
                    _ => null,
                };
                if (image is { IsNone: false } texture)
                {
                    _texture = RenderAssets.AcquireTexture(texture);
                }
                else if ((_thumbnail = shell.Thumbnails.Acquire(asset, _tile.Kind)) is not null)
                {
                    _thumbnail.Ready += Update;
                }
            }
            Update();
        }

        protected override void OnDetached(UIRoot root)
        {
            if (_texture.Generation != 0)
            {
                RenderAssets.ReleaseTexture(_texture);
                _texture = default;
            }
            if (_thumbnail is not null)
            {
                _thumbnail.Ready -= Update;
                _tile._panel.Shell.Thumbnails.Release(_thumbnail);
                _thumbnail = null;
            }
        }

        // Which parts show: the kind's icon until there's an image; the
        // badge on a rendered thumbnail big enough to carry one.
        private void Update()
        {
            bool image = Image.Generation != 0;
            _kind.Visibility = image ? Visibility.Collapsed : Visibility.Visible;
            _badge.Visibility = image && _thumbnail?.Texture.Generation is not (null or 0) && Width >= 64
                ? Visibility.Visible
                : Visibility.Collapsed;
            InvalidateVisual();
        }

        protected override void OnDraw(Canvas canvas)
        {
            TextureHandle image = Image;
            if (image.Generation == 0)
            {
                return;
            }
            // Fitted, keeping its shape (a texture may not be square).
            Vector2 area = ActualSize - new Vector2(4);
            TextureSize texels = Crucible.Render.Api.TextureSize(image);
            Vector2 size = area;
            if (texels.Width > 0 && texels.Height > 0)
            {
                float aspect = texels.Width / (float)texels.Height;
                size = aspect >= 1 ? new Vector2(area.X, area.X / aspect) : new Vector2(area.Y * aspect, area.Y);
            }
            canvas.DrawImage(image, (ActualSize - size) * 0.5f, size);
        }
    }

    /// <summary>The Lucide icon a kind shows (ADR 0132).</summary>
    internal static string IconOf(string kind) => kind switch
    {
        "Folder" => "folder",
        "Model" => "box",
        "Prefab" => "package",
        "Texture" => "image",
        "Scene" => "clapperboard",
        "Material" => "circle-dot",
        "Shader" => "code-xml",
        "Font" => "type",
        "Style" => "palette",
        "Sound" => "audio-lines",
        "AnimationStateMachine" => "workflow",
        "UILayout" => "layout-template",
        "Chain" => "spline",
        _ => ImporterIcons.GetValueOrDefault(kind, "file"),
    };

    /// <summary>The icons plugins' importers name (<see cref="Importer.Icon"/>, ADR 0138), by importer.</summary>
    internal static readonly Dictionary<string, string> ImporterIcons = new(StringComparer.Ordinal);
}
