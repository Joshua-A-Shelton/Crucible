using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Platform;
using Crucible.Scenes;
using Crucible.UI;
using H = Crucible.Editor.HierarchyChecks;
using V = Crucible.Editor.ViewportChecks;

namespace Crucible.Editor;

/// <summary>
/// Renaming and deleting in the Assets panel checking itself (ADR 0071),
/// for CTest's launcher.jit.asset-files: run with the Diorama's project and
/// <c>--game-arg check-asset-files=&lt;folder&gt;</c>. On a copy of it: F2
/// on a texture's tile, its name's stem selected, a new name typed and
/// Enter, the sidecar and asset ID moving with it, undone and redone;
/// Escape keeping the name; clashes, a changed extension and bad names
/// refused; Delete on a tile deleting the file and its sidecar, not the
/// scene's selection, and undo writing them back; the folder holding the
/// open scene renamed, the scene's path following; a folder deleted and
/// written back; the tile menu's items; the folder tree's menu, renaming
/// in a row; and Create, whose items are named before they're made.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class AssetFileChecks : GameSystem
{
    private const int ScancodeReturn = 40, ScancodeEscape = 41, ScancodeF2 = 59, ScancodeDelete = 76;

    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";
    private FrameContext? _context;

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-asset-files", out string? folder))
        {
            Enabled = false;
            return;
        }
        _folder = folder;
        _context = context;
        _script = Script().GetEnumerator();
        _wait = 3;
    }

    public override void Run(FrameContext context)
    {
        if (_script is null || _wait-- > 0)
        {
            return;
        }
        try
        {
            if (_script.MoveNext())
            {
                _wait = _script.Current;
                return;
            }
        }
        catch (Exception exception)
        {
            Check(false, "the script ran", exception.ToString());
        }
        _script = null;
        Console.WriteLine(_failures == 0
            ? $"AssetFileChecks: all {_checks} checks passed"
            : $"AssetFileChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        AssetChecks.OpenCopy(shell, Path.Combine(Path.GetFullPath(_folder), "asset-files-project"),
            Path.Combine("Assets", "Scenes", "Village.crscene"));
        shell.RestoreLayout(null);
        shell.OpenPanel("Assets");
        yield return 3;
        AssetsPanel assets = shell.Main.DockSpace.Panels.OfType<AssetsPanel>().Single();
        UIRoot root = shell.Main.Root;
        Project project = shell.Project!;
        AssetDatabase database = shell.Database!;
        string status() => shell.Main.StatusBar.Text;
        AssetTile? Tile(string path) => assets.Tiles.FirstOrDefault(tile => tile.Path == path);
        void Run(string command) => shell.Commands.Find(command)!.Execute();

        // The tile menu: Rename and Delete, with their keys.
        assets.ShowFolder("Textures");
        yield return 2;
        AssetTile grass = Tile("Textures/Grass.png")!;
        AssetId grassId = grass.Asset!.Id;
        ContextMenu menu = assets.ShowMenu(grass, default);
        MenuItem[] items = [.. menu.Items.OfType<MenuItem>()];
        Check(items.FirstOrDefault(item => item.Title == "Rename")?.Shortcut is { Keycode: Keycode.F2 } &&
              items.FirstOrDefault(item => item.Title == "Delete")?.Shortcut is { Keycode: Keycode.Delete },
            "a tile's menu has Rename (F2) and Delete (Delete)", string.Join(", ", items.Select(item => item.Title)));
        menu.Close();
        yield return 1;

        // F2: the name becomes a field, its stem selected; typing replaces it and Enter renames.
        grass.Focus();
        H.Send(root, H.KeyDown(ScancodeF2, Keycode.F2));
        Check(grass.IsRenaming && root.FocusedElement is TextField, "F2 on a tile turns its name into a text field");
        Check(grass.NameField is { SelectionStart: 0, SelectionLength: 5 }, "the name is selected without its extension",
            $"{grass.NameField?.SelectionStart}+{grass.NameField?.SelectionLength}");
        H.Type(root, "Turf");
        H.Send(root, H.KeyDown(ScancodeReturn, Keycode.Return));
        yield return 3;
        Check(File.Exists(project.FileOf("Textures/Turf.png")) && File.Exists(project.FileOf("Textures/Turf.png" + Sidecar.Extension)) &&
              !File.Exists(project.FileOf("Textures/Grass.png")) && !File.Exists(project.FileOf("Textures/Grass.png" + Sidecar.Extension)),
            "Enter renames the file and its sidecar with it");
        Check(database.Find("Textures/Turf.png")?.Id == grassId, "the renamed asset keeps its ID");
        Check(Tile("Textures/Turf.png") is { IsSelected: true }, "the renamed tile is selected");
        Run("Edit.Undo");
        yield return 3;
        Check(File.Exists(project.FileOf("Textures/Grass.png")) && database.Find("Textures/Grass.png")?.Id == grassId,
            "undo puts the name back");
        Run("Edit.Redo");
        yield return 3;
        Check(database.Find("Textures/Turf.png")?.Id == grassId, "redo renames it again");

        // Escape keeps the name.
        AssetTile turf = Tile("Textures/Turf.png")!;
        turf.Focus();
        H.Send(root, H.KeyDown(ScancodeF2, Keycode.F2));
        H.Type(root, "Moss");
        H.Send(root, H.KeyDown(ScancodeEscape, Keycode.Escape));
        yield return 2;
        Check(!turf.IsRenaming && File.Exists(project.FileOf("Textures/Turf.png")) && !File.Exists(project.FileOf("Textures/Moss.png")),
            "Escape keeps the old name");

        // Refused: a name taken, a changed extension, bad names.
        Check(!shell.RenameAssetFile("Textures/Turf.png", "Leaves.png") && status() == "Leaves.png exists already: pick another name",
            "a name that's taken is refused", status());
        Check(!shell.RenameAssetFile("Textures/Turf.png", "Turf.jpg") && status() == "Keep the .png extension",
            "a changed extension is refused", status());
        foreach (string bad in (string[])["", ".png", "a/b.png", "a:b.png"])
        {
            Check(!shell.RenameAssetFile("Textures/Turf.png", bad) && status().StartsWith("A name can't", StringComparison.Ordinal),
                $"the name \"{bad}\" is refused", status());
        }
        Check(File.Exists(project.FileOf("Textures/Turf.png")), "refused names change nothing");

        // Delete on a tile: the file and its sidecar go, the scene's selection stays; undo writes them back.
        World world = _context!.World;
        Entity selected = RootOrder.RootsOf(world).First();
        shell.Selection.Set([selected]);
        string leaves = project.FileOf("Textures/Leaves.png");
        byte[] leavesBytes = File.ReadAllBytes(leaves), leavesMeta = File.ReadAllBytes(leaves + Sidecar.Extension);
        AssetId leavesId = database.Find("Textures/Leaves.png")!.Id;
        Tile("Textures/Leaves.png")!.Focus();
        H.Send(root, H.KeyDown(ScancodeDelete, Keycode.Delete));
        yield return 3;
        Check(!File.Exists(leaves) && !File.Exists(leaves + Sidecar.Extension), "Delete on a tile deletes the file and its sidecar");
        Check(status() == "Deleted Textures/Leaves.png: Ctrl+Z brings it back", "the status line says what went", status());
        Check(world.IsAlive(selected), "the scene's selection isn't deleted with it");
        Check(Tile("Textures/Leaves.png") is null, "its tile is gone");
        Run("Edit.Undo");
        yield return 3;
        Check(File.Exists(leaves) && File.ReadAllBytes(leaves).AsSpan().SequenceEqual(leavesBytes) &&
              File.ReadAllBytes(leaves + Sidecar.Extension).AsSpan().SequenceEqual(leavesMeta),
            "undo writes the file and its sidecar back");
        Check(database.Find("Textures/Leaves.png")?.Id == leavesId, "the restored asset keeps its ID");

        // The open scene's folder renamed: the scene's path follows, and back on undo.
        string scenePath = shell.ScenePath!;
        bool dirty = shell.IsDirty;
        Check(shell.RenameAssetFile("Scenes", "Levels"), "a folder renames");
        yield return 3;
        Check(shell.ScenePath == Path.GetFullPath(project.FileOf("Levels/Village.crscene")) && File.Exists(shell.ScenePath),
            "the open scene's path follows its folder", shell.ScenePath ?? "none");
        Check(shell.IsDirty == dirty, "renaming its folder doesn't change the scene");
        Run("Edit.Undo");
        yield return 3;
        Check(shell.ScenePath == scenePath && Directory.Exists(project.FileOf("Scenes")) && !Directory.Exists(project.FileOf("Levels")),
            "undo moves the folder and the scene's path back", shell.ScenePath ?? "none");
        Check(shell.RenameAssetFile("Textures", "TEXTURES") && Directory.Exists(project.FileOf("TEXTURES")),
            "only the case of a folder's name changes");
        Run("Edit.Undo");
        yield return 3;

        // A folder's tile renamed from its menu, by pointer and keys as a person would.
        assets.ShowFolder("");
        yield return 2;
        AssetTile scenes = Tile("Scenes")!;
        V.Click(root, V.Center(scenes));
        ContextMenu folderMenu = assets.ShowMenu(scenes, V.Center(scenes));
        yield return 2;
        MenuItem? rename = folderMenu.Items.OfType<MenuItem>().FirstOrDefault(item => item.Title == "Rename");
        Check(rename is not null, "a folder tile's menu has Rename");
        if (rename is not null)
        {
            V.Click(root, V.Center(rename));
            yield return 2;
            scenes = Tile("Scenes")!;
            Check(scenes.IsRenaming && root.FocusedElement is TextField, "Rename in a folder tile's menu turns its name into a text field",
                root.FocusedElement?.GetType().Name ?? "nothing focused");
            H.Type(root, "Levels");
            H.Send(root, H.KeyDown(ScancodeReturn, Keycode.Return));
            yield return 3;
            Check(Directory.Exists(project.FileOf("Levels")) && !Directory.Exists(project.FileOf("Scenes")),
                "typing a name and Enter renames the folder");
            Run("Edit.Undo");
            yield return 3;
        }

        // The folder tree: a row's menu renames and deletes; a root's doesn't, but creates.
        assets.ShowFolder("Textures");
        yield return 2;
        string[] Titles(Menu menu) => [.. menu.Items.OfType<MenuItem>().Select(item => item.Title)];
        ContextMenu rowMenu = assets.ShowFolderMenu("Textures", default, assets.Folders);
        Check(Titles(rowMenu) is ["Rename", "Delete", "Create", "Refresh"], "a folder row's menu", string.Join(", ", Titles(rowMenu)));
        rowMenu.Close();
        ContextMenu rootMenu = assets.ShowFolderMenu("", default, assets.Folders);
        Check(Titles(rootMenu) is ["Create", "Refresh"], "the Assets row's menu has no Rename or Delete", string.Join(", ", Titles(rootMenu)));
        Menu? rootCreate = rootMenu.Items.OfType<MenuItem>().FirstOrDefault(item => item.Title == "Create")?.Submenu;
        Check(rootCreate is not null && Titles(rootCreate).Take(2).SequenceEqual(["Folder", "Scene"]), "Create's first items are Folder and Scene",
            rootCreate is null ? "no Create" : string.Join(", ", Titles(rootCreate)));
        rootMenu.Close();
        rowMenu = assets.ShowFolderMenu("Textures", default, assets.Folders);
        yield return 1;
        V.Click(root, V.Center(rowMenu.Items.OfType<MenuItem>().First(item => item.Title == "Rename")));
        yield return 2;
        Check(root.FocusedElement is TextField, "Rename in a row's menu edits its name in the tree");
        H.Type(root, "Pictures");
        H.Send(root, H.KeyDown(ScancodeReturn, Keycode.Return));
        yield return 3;
        Check(Directory.Exists(project.FileOf("Pictures")) && !Directory.Exists(project.FileOf("Textures")) && assets.Folder == "Pictures",
            "Enter renames the folder, and the panel follows it", assets.Folder);
        Run("Edit.Undo");
        yield return 3;
        Check(Directory.Exists(project.FileOf("Textures")), "undo puts the folder's name back");

        // A right-click on the empty space by the tiles opens the shown folder's menu.
        int popups = root.Popups.Count;
        System.Numerics.Vector2 empty = new(assets.Bounds.Right - 20, assets.Bounds.Bottom - 20);
        H.Send(root, V.Motion(empty), V.RightButton(empty, true), V.RightButton(empty, false));
        yield return 2;
        Check(root.Popups.Count == popups + 1, "a right-click by the tiles opens a menu");
        H.Send(root, H.KeyDown(ScancodeEscape, Keycode.Escape));
        yield return 2;

        // Create > Folder: a tile with its name open, nothing made until the name's kept, while the panel refreshes.
        assets.NewFolder("Textures");
        yield return 5;
        AssetTile? made = Tile("Textures/New Folder");
        Check(!Directory.Exists(project.FileOf("Textures/New Folder")) && made is { IsRenaming: true, IsFolder: true } && root.FocusedElement is TextField,
            "Create > Folder shows New Folder, its name open and nothing made");
        H.Type(root, "Decals");
        H.Send(root, H.KeyDown(ScancodeReturn, Keycode.Return));
        yield return 3;
        Check(Directory.Exists(project.FileOf("Textures/Decals")) && !Directory.Exists(project.FileOf("Textures/New Folder")) &&
              Tile("Textures/Decals") is { IsSelected: true } && Tile("Textures/New Folder") is null,
            "typing a name and Enter makes it, selected");
        Check(shell.CreateAssetFolder(shell.FreeAssetPath("Textures", "New Folder")) == "Textures/New Folder" &&
              shell.FreeAssetPath("Textures", "New Folder") == "Textures/New Folder 2",
            "a taken name gets a number");
        Run("Edit.Undo");
        Run("Edit.Undo");
        yield return 3;
        Check(!Directory.Exists(project.FileOf("Textures/Decals")) && !Directory.Exists(project.FileOf("Textures/New Folder")),
            "undo removes the folders made, one step each");

        // Create > Scene: its name without the extension; Escape makes nothing.
        string? editing = shell.ScenePath;
        int undos = shell.History.UndoCount;
        string Scene(string name) => project.FileOf($"Textures/{name}.crscene");
        assets.NewScene("Textures");
        yield return 5;
        AssetTile? newScene = Tile("Textures/New Scene.crscene");
        Check(newScene is { IsRenaming: true, Kind: "Scene", NameField: { Text: "New Scene", SelectionStart: 0, SelectionLength: 9 } },
            "Create > Scene opens the name without its extension, all selected", newScene?.NameField?.Text ?? "none");
        H.Type(root, "Never");
        H.Send(root, H.KeyDown(ScancodeEscape, Keycode.Escape));
        yield return 3;
        Check(!File.Exists(Scene("New Scene")) && !File.Exists(Scene("Never")) && Tile("Textures/New Scene.crscene") is null &&
              shell.History.UndoCount == undos, "Escape makes nothing");

        // A name it can't have stays open, whether by Enter or a click elsewhere, and through a refresh.
        assets.NewScene("Textures");
        yield return 2;
        H.Type(root, "a/b");
        H.Send(root, H.KeyDown(ScancodeReturn, Keycode.Return));
        yield return 2;
        newScene = Tile("Textures/New Scene.crscene");
        Check(newScene is { IsRenaming: true, NameField: { Text: "a/b", IsFocused: true } } && status().StartsWith("A name can't", StringComparison.Ordinal) &&
              shell.History.UndoCount == undos, "a bad name stays open, the status bar saying why", status());
        H.Send(root, V.Motion(empty), V.Button(empty, true), V.Button(empty, false));
        yield return 2;
        shell.RefreshAssets();
        yield return 3;
        newScene = Tile("Textures/New Scene.crscene");
        Check(newScene is { IsRenaming: true, NameField: { Text: "a/b", IsFocused: false } } && shell.History.UndoCount == undos,
            "clicking elsewhere leaves it open too, and so does a refresh", newScene?.NameField?.Text ?? "gone");
        newScene?.NameField?.Focus();
        newScene?.NameField?.SelectAll();
        H.Type(root, "Alpine.crscene");
        H.Send(root, V.Motion(empty), V.Button(empty, true), V.Button(empty, false));
        yield return 3;
        Check(File.Exists(Scene("Alpine")) && !File.Exists(Scene("Alpine.crscene")) && Tile("Textures/Alpine.crscene") is { IsSelected: true, IsRenaming: false } &&
              shell.ScenePath == editing, "clicking elsewhere with a good name makes it, a typed extension not doubled, without opening it", shell.ScenePath ?? "untitled");
        assets.NewScene("Textures");
        yield return 2;
        H.Type(root, "Alpine");
        H.Send(root, H.KeyDown(ScancodeReturn, Keycode.Return));
        yield return 2;
        Check(Tile("Textures/New Scene.crscene") is { IsRenaming: true } && status() == "Alpine.crscene exists already: pick another name",
            "a taken name stays open", status());
        assets.ShowFolder("Models");
        yield return 2;
        assets.ShowFolder("Textures");
        yield return 2;
        Check(Tile("Textures/New Scene.crscene") is null && shell.History.UndoCount == undos + 1, "another folder shown gives it up");

        // A shader's name is its material's too.
        assets.NewShader("Textures");
        yield return 2;
        H.Type(root, "2D Water");
        H.Send(root, H.KeyDown(ScancodeReturn, Keycode.Return));
        yield return 2;
        Check(Tile("Textures/New Shader.slang") is { IsRenaming: true } && status() == "A shader's name must start with a letter" &&
              !File.Exists(project.FileOf("Textures/2D Water.slang")), "a shader's name can't start with a digit", status());
        H.Send(root, H.KeyDown(ScancodeEscape, Keycode.Escape));
        yield return 2;

        // Each item of the menu names what it makes first, a plugin's too.
        foreach (string title in (string[])["Folder", "Scene", "Animation State Machine", "UI Layout", "UI Theme", "Shader", "Foliage", "Chain", "Particle Effect", "Particle Effect 2D"])
        {
            ContextMenu fresh = assets.ShowFolderMenu("Textures", empty, assets);
            yield return 2;
            MenuItem creates = fresh.Items.OfType<MenuItem>().First(each => each.Title == "Create");
            H.Send(root, V.Motion(V.Center(creates)));
            yield return 2;
            MenuItem? item = creates.Submenu!.Items.OfType<MenuItem>().FirstOrDefault(each => each.Title == title);
            if (item is not null)
            {
                V.Click(root, V.Center(item));
            }
            yield return 3;
            AssetTile[] open = [.. assets.Tiles.Where(tile => tile.IsRenaming)];
            if (item is not null) // a plugin the project doesn't have
            {
                Check(open is [{ NameField.IsFocused: true }] && open[0].NameField!.Text == "New " + title && (title == "Folder" || open[0].Kind != "File"),
                    $"Create > {title} opens a name first", open.Length == 0 ? "none" : $"{open[0].NameField!.Text}, {open[0].Kind}");
            }
            if (title == "UI Theme")
            {
                V.Save(shell.Main.Surface, Path.Combine(Path.GetFullPath(_folder), "asset-files-naming.png"));
            }
            H.Send(root, H.KeyDown(ScancodeEscape, Keycode.Escape));
            yield return 2;
        }
        Check(shell.History.UndoCount == undos + 1 && !assets.Tiles.Any(tile => tile.IsRenaming), "and Escape made none of them");
        using (World loaded = new())
        {
            Scenes.Scene.Load(loaded, File.ReadAllBytes(Scene("Alpine")));
            Check(database.Find("Textures/Alpine.crscene") is not null && loaded.EntityCount == 0, "it's an empty scene the database knows",
                $"{loaded.EntityCount} entities");
        }
        Run("Edit.Undo");
        yield return 3;
        Check(!File.Exists(Scene("Alpine")), "undo removes it");
        assets.Focus();
        yield return 1;

        // A folder deleted with what's in it, and written back.
        string models = project.FileOf("Models");
        int files = Directory.EnumerateFiles(models).Count(file => !file.EndsWith(Sidecar.Extension, StringComparison.Ordinal));
        AssetId houseId = database.Find("Models/House.gltf")!.Id;
        assets.ShowFolder("");
        yield return 2;
        assets.Delete(Tile("Models")!);
        yield return 3;
        Check(!Directory.Exists(models) && status() == $"Deleted Models ({files} files): Ctrl+Z brings it back",
            "a folder deletes with what's in it", status());
        Run("Edit.Undo");
        yield return 3;
        Check(Directory.Exists(models) && database.Find("Models/House.gltf")?.Id == houseId,
            "undo writes the folder back, its assets' IDs kept");
    }

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"AssetFileChecks: FAILED: {what} {detail}");
        }
    }
}
