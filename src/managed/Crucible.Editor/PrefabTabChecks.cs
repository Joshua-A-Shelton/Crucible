using System.Numerics;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Platform;
using Crucible.Scenes;
using Crucible.UI;
using V = Crucible.Editor.ViewportChecks;

namespace Crucible.Editor;

/// <summary>
/// The Prefab tab and editor documents checking themselves (ADR 0150, 0151),
/// for CTest's launcher.jit.prefab-tab: run with the Diorama's project and
/// <c>--game-arg check-prefab-tab=&lt;folder&gt;</c>. On a copy of the
/// village, with a Cottage prefab placed twice: Open Prefab opens its tab
/// and brings its document to the front, the Hierarchy following; an edit
/// there marks the tab, undoes and redoes in its own history, and leaves
/// the scene alone; Ctrl+S writes the file and both instances follow; a
/// press in either view brings its document to the front, each keeping its
/// selection; the scene's prefab commands stay out of the tab; a model's
/// parts can't be deleted there; closing with unsaved changes asks; the tab
/// can't come to the front while the game plays; and a .crprefab opened
/// from Assets opens its tab.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class PrefabTabChecks : GameSystem
{
    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";
    private FrameContext? _context;

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-prefab-tab", out string? folder))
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
            ? $"PrefabTabChecks: all {_checks} checks passed"
            : $"PrefabTabChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        AssetChecks.OpenCopy(shell, Path.Combine(Path.GetFullPath(_folder), "prefab-tab-project"),
            Path.Combine("Assets", "Scenes", "Village.crscene"));
        shell.RestoreLayout(null);
        yield return 3;
        HierarchyPanel hierarchy = shell.Main.DockSpace.Panels.OfType<HierarchyPanel>().Single();
        ViewportPanel viewport = shell.Main.DockSpace.Panels.OfType<ViewportPanel>().Single();
        UIRoot root = shell.Main.Root;
        World scene = _context!.World;
        Project project = shell.Project!;
        void Run(string command) => shell.Commands.Find(command)!.Execute();
        string NameOf(World world, Entity entity) => world.Has(entity, Components.Of<EntityName>()) ? world.GetManaged<EntityName>(entity).Value : "";
        Entity Named(World world, Entity parent, string name)
        {
            Span<Entity> children = stackalloc Entity[32];
            int count = world.ChildrenOf(parent, children);
            for (int i = 0; i < count; ++i)
            {
                if (NameOf(world, children[i]) == name)
                {
                    return children[i];
                }
            }
            return Entity.Null;
        }

        // A Cottage prefab holding the village's house, placed twice.
        Entity house = RootOrder.RootsOf(scene).FirstOrDefault(entity => shell.LabelOf(entity) == "House");
        Check(!house.IsNull, "the village has a house");
        if (house.IsNull)
        {
            yield break;
        }
        Entity cottage = shell.CreateEmpty(Entity.Null);
        shell.Rename(cottage, "Cottage");
        shell.Reparent(house, cottage, -1);
        shell.CreatePrefabsAt([cottage], project.FileOf("Scenes/Cottage.crprefab"));
        yield return 3;
        ulong cottageId = SceneIds.IdOf(scene, cottage);
        Entity second = shell.Duplicate(cottage);
        ulong secondId = SceneIds.IdOf(scene, second);
        shell.SaveScene();
        yield return 2;
        int sceneSteps = shell.SceneDocument.History.UndoCount;
        string prefabFile = project.FileOf("Scenes/Cottage.crprefab");
        byte[] savedPrefab = File.ReadAllBytes(prefabFile);

        // Open Prefab: its tab, its document in front, the Hierarchy following.
        shell.Selection.Selected = cottage;
        Check(shell.Commands.Find("Hierarchy.OpenPrefab")!.CanExecute, "Open Prefab is there for a prefab's instance");
        Run("Hierarchy.OpenPrefab");
        yield return 4;
        PrefabWorkspace? tab = shell.Workspaces.OfType<PrefabWorkspace>().SingleOrDefault();
        Check(tab is { Title: "Prefab: Cottage.crprefab" } && tab.Group?.ActivePanel == tab, "Open Prefab opens its tab, shown", tab?.Title ?? "none");
        if (tab?.Document is not PrefabDocument document)
        {
            Check(false, "the tab has its document");
            yield break;
        }
        World world = document.World;
        Check(shell.Document == document && !shell.IsSceneDocument && shell.Selection.Count == 0, "its document comes to the front");
        Check(hierarchy.TitleDetail == "Cottage.crprefab" && hierarchy.Tree.RowCount > 0 &&
              RootOrder.RootsOf(world) is [var top] && NameOf(world, top) == "Cottage",
            "the Hierarchy shows the prefab", $"{hierarchy.TitleDetail}, {RootOrder.RootsOf(world).Count} at the top");
        Entity prefabRoot = RootOrder.RootsOf(world).FirstOrDefault();
        Span<Entity> under = stackalloc Entity[4];
        Entity prefabHouse = world.ChildrenOf(prefabRoot, under) > 0 ? under[0] : Entity.Null;
        Check(!prefabHouse.IsNull && world.Has(prefabHouse, Components.Of<PrefabInstance>()), "the prefab holds the house");

        // An edit in the tab: its own history, the tab marked, the scene left alone.
        shell.Selection.Selected = prefabHouse;
        shell.Rename(prefabHouse, "Home");
        yield return 2;
        Check(document.IsDirty && tab.HasUnsavedChanges && hierarchy.HasUnsavedChanges, "an edit marks the tab and the Hierarchy unsaved");
        Check(shell.SceneDocument.History.UndoCount == sceneSteps && !shell.IsDirty, "the scene's history and saved state don't change");
        Run("Edit.Undo");
        yield return 1;
        Check(NameOf(world, prefabHouse) == "" && !document.IsDirty, "undo in the tab undoes its edit", NameOf(world, prefabHouse));
        Run("Edit.Redo");
        yield return 1;
        Check(NameOf(world, prefabHouse) == "Home", "and redo does it again");

        // The scene's prefab commands stay out of the tab; a model's parts can't be deleted there.
        Check(!shell.Commands.Find("Hierarchy.CreatePrefab")!.CanExecute && !shell.Commands.Find("Hierarchy.UnpackPrefab")!.CanExecute,
            "Create Prefab and Unpack aren't offered in the tab");
        Span<Entity> parts = stackalloc Entity[8];
        Entity part = world.ChildrenOf(prefabHouse, parts) > 0 ? parts[0] : Entity.Null;
        if (!part.IsNull)
        {
            shell.Delete(part);
            Check(world.IsAlive(part) && shell.Main.StatusBar.Text.Contains("is a model", StringComparison.Ordinal),
                "a model's part can't be deleted in the tab", shell.Main.StatusBar.Text);
        }

        // Ctrl+S: the file written, both instances follow, the scene's own state kept.
        Run("File.SaveScene");
        yield return 3;
        Check(!document.IsDirty && !tab.HasUnsavedChanges && !File.ReadAllBytes(prefabFile).AsSpan().SequenceEqual(savedPrefab),
            "Ctrl+S in the tab writes the prefab");
        Entity firstCottage = SceneIds.Find(scene, cottageId), secondCottage = SceneIds.Find(scene, secondId);
        Check(!Named(scene, firstCottage, "Home").IsNull && !Named(scene, secondCottage, "Home").IsNull,
            "both instances in the scene follow the saved prefab");
        Check(shell.SceneDocument.History.UndoCount == sceneSteps && !shell.IsDirty, "saving the prefab leaves the scene's history and saved state");

        // Its top entity renamed and saved: every instance takes the name, none keeping the old one.
        shell.Rename(prefabRoot, "Cottage Cheese");
        Run("File.SaveScene");
        yield return 3;
        Check(NameOf(scene, SceneIds.Find(scene, cottageId)) == "Cottage Cheese" &&
              NameOf(scene, SceneIds.Find(scene, secondId)) == "Cottage Cheese",
            "renaming the prefab's top entity renames both instances",
            $"{NameOf(scene, SceneIds.Find(scene, cottageId))}, {NameOf(scene, SceneIds.Find(scene, secondId))}");
        firstCottage = SceneIds.Find(scene, cottageId);

        // A press in a view brings its document to the front, each keeping its selection.
        shell.ActivateDocument(shell.SceneDocument);
        shell.Selection.Selected = firstCottage;
        shell.ActivateDocument(document);
        yield return 1;
        Check(shell.Selection.Selected.Value == prefabHouse.Value, "the tab's document kept its own selection");
        // A tab's header clicked brings its document forward, the Hierarchy's rows with it.
        V.Click(root, V.Center(TabOf(viewport)));
        yield return 2;
        Check(shell.IsSceneDocument && hierarchy.TitleDetail == "Village.crscene" &&
              hierarchy.Tree.RowOf(firstCottage.Value)?.Text == "Cottage Cheese",
            "clicking the Viewport's tab brings the scene forward, its rows shown", hierarchy.TitleDetail);
        V.Click(root, V.Center(TabOf(tab)));
        yield return 2;
        Check(shell.Document == document && hierarchy.Tree.RowCount > 0 &&
              hierarchy.Tree.RowOf(prefabRoot.Value)?.Text == "Cottage Cheese" && hierarchy.Tree.RowOf(firstCottage.Value) is null,
            "clicking the prefab's tab brings it forward, its rows shown", hierarchy.TitleDetail);
        V.Click(root, V.Center(TabOf(viewport)));
        yield return 2;
        V.Click(root, V.Center(viewport.View));
        yield return 2;
        Check(shell.IsSceneDocument && hierarchy.TitleDetail == "Village.crscene", "a press in the Viewport brings the scene to the front",
            hierarchy.TitleDetail);
        Check(SceneIds.IdOf(scene, shell.Selection.Selected) is var picked && picked != 0 || shell.Selection.Count == 0,
            "the Viewport's press acts on the scene");
        tab.Group?.Activate(tab);
        yield return 2;
        Vector2 inView = V.Center(tab.View) + new Vector2(tab.View.Bounds.Width * 0.4f, tab.View.Bounds.Height * 0.4f);
        H(root, V.Motion(inView), V.RightButton(inView, true), V.RightButton(inView, false));
        yield return 2;
        Check(shell.Document == document, "a press in the tab's view brings its document to the front");
        root.Popups.LastOrDefault()?.Close();

        // Closing with unsaved changes asks: Cancel keeps it, Save writes it and closes it.
        shell.Rename(prefabHouse, "Cabin");
        shell.ClosePanel(tab);
        yield return 1;
        Dialog? asked = shell.CloseDialog;
        Check(asked is not null && shell.Workspaces.Contains(tab), "closing a tab with unsaved changes asks first");
        if (asked is not null)
        {
            V.Click(root, V.Center(HierarchyChecks.DialogButton(asked, "Cancel")));
            yield return 2;
            Check(shell.Workspaces.Contains(tab), "Cancel keeps the tab");
            shell.ClosePanel(tab);
            yield return 1;
            if (shell.CloseDialog is { } again)
            {
                V.Click(root, V.Center(HierarchyChecks.DialogButton(again, "Save")));
                yield return 3;
            }
        }
        Check(!shell.Workspaces.Contains(tab) && shell.IsSceneDocument, "Save closes it, and the scene comes back to the front",
            shell.Main.StatusBar.Text);
        Check(FirstChildName(SceneIds.Find(scene, cottageId), scene) == "Cabin" && FirstChildName(SceneIds.Find(scene, secondId), scene) == "Cabin",
            "and both instances follow what it saved", FirstChildName(SceneIds.Find(scene, cottageId), scene));

        // While the game plays, the tab can be looked at, not brought to the front.
        tab = shell.OpenPrefabOf(SceneIds.Find(scene, cottageId));
        yield return 2;
        shell.Play();
        yield return 2;
        Check(shell.IsSceneDocument, "playing brings the scene to the front");
        Check(tab?.Document is { } opened && !shell.ActivateDocument(opened) &&
              shell.Main.StatusBar.Text == "Stop playing to change Cottage.crprefab", "the tab can't come to the front while playing",
            shell.Main.StatusBar.Text);
        shell.Stop();
        yield return 2;
        Check(tab?.Document is { } back && shell.Document == back, "after Stop the tab asked for comes to the front");
        if (tab is { Document: { } dropped })
        {
            shell.Rename(RootOrder.RootsOf(dropped.World)[0], "Shack");
            shell.ClosePanel(tab);
            yield return 1;
            if (shell.CloseDialog is { } asking)
            {
                V.Click(root, V.Center(HierarchyChecks.DialogButton(asking, "Don't Save")));
                yield return 2;
            }
            Check(!shell.Workspaces.Contains(tab) && shell.IsSceneDocument, "Don't Save closes it");
            Check(NameOf(scene, SceneIds.Find(scene, cottageId)) == "Cottage Cheese", "what wasn't saved doesn't reach the scene");
        }

        // A .crprefab opened from Assets opens its tab.
        shell.OpenPanel("Assets");
        AssetsPanel assets = shell.Main.DockSpace.Panels.OfType<AssetsPanel>().Single();
        assets.ShowFolder("Scenes");
        yield return 2;
        if (assets.Tiles.FirstOrDefault(tile => tile.Path == "Scenes/Cottage.crprefab") is { } prefabTile)
        {
            assets.Open(prefabTile);
            yield return 3;
        }
        Check(shell.Workspaces.OfType<PrefabWorkspace>().Any() && !shell.IsSceneDocument, "opening a .crprefab in Assets opens its tab");
    }

    private static void H(UIRoot root, params InputEvent[] events) => root.ProcessInput(events);

    private static DockTab TabOf(EditorPanel panel) => panel.Group!.Tabs.OfType<DockTab>().Single(tab => tab.Panel == panel);

    // The name of an instance's first child: its house, renamed or not.
    private static string FirstChildName(Entity instance, World world)
    {
        Span<Entity> children = stackalloc Entity[8];
        return !instance.IsNull && world.ChildrenOf(instance, children) > 0 && world.Has(children[0], Components.Of<EntityName>())
            ? world.GetManaged<EntityName>(children[0]).Value
            : "";
    }

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"PrefabTabChecks: FAILED: {what} {detail}");
        }
    }
}
