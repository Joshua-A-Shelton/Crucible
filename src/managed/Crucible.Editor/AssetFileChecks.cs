using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Platform;
using Crucible.Scenes;
using Crucible.UI;
using H = Crucible.Editor.HierarchyChecks;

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
/// written back; and the tile menu's items.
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
