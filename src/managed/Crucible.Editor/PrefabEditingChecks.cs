using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Scenes;
using Crucible.Serialization;
using Crucible.UI;
using H = Crucible.Editor.HierarchyChecks;
using V = Crucible.Editor.ViewportChecks;

namespace Crucible.Editor;

/// <summary>
/// Prefab editing checking itself (ADR 0150), for CTest's
/// launcher.jit.prefab-editing: run with the Diorama's project and
/// <c>--game-arg check-prefab-editing=&lt;folder&gt;</c>. On a copy of the
/// village: Create Prefab of an entity holding a house (the dialog's answer
/// refused outside Assets and over a file), undone and redone;
/// a field applied to it, reaching another instance; the prefab nested in
/// another, a field applied to each level from its submenu, and where a
/// value comes from; Delete inside an instance and Restore Removed; Apply
/// All Overrides with an added entity, which takes the prefab's ID; Unpack Prefab; a row dragged into
/// Assets, a label naming where; and the scene saving as it loads.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class PrefabEditingChecks : GameSystem
{
    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";
    private FrameContext? _context;

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-prefab-editing", out string? folder))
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
            ? $"PrefabEditingChecks: all {_checks} checks passed"
            : $"PrefabEditingChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        AssetChecks.OpenCopy(shell, Path.Combine(Path.GetFullPath(_folder), "prefab-editing-project"),
            Path.Combine("Assets", "Scenes", "Village.crscene"));
        shell.RestoreLayout(null);
        yield return 3;
        HierarchyPanel hierarchy = shell.Main.DockSpace.Panels.OfType<HierarchyPanel>().Single();
        InspectorPanel inspector = shell.Main.DockSpace.Panels.OfType<InspectorPanel>().Single();
        TreeView tree = hierarchy.Tree;
        UIRoot root = shell.Main.Root;
        World world = _context!.World;
        Selection selection = shell.Selection;
        Project project = shell.Project!;
        string transform = SavedComponents.All().First(saved => saved.Type == typeof(LocalTransform)).Name;
        Entity Find(ulong id) => SceneIds.Find(world, id);
        ulong IdOf(Entity entity) => SceneIds.IdOf(world, entity);

        Entity house = Enumerable.Range(0, tree.RowCount).Select(tree.RowNode).Select(EntityOf)
            .FirstOrDefault(entity => shell.LabelOf(entity) == "House");
        Check(!house.IsNull, "the village has a house");
        if (house.IsNull)
        {
            yield break;
        }

        // Create Prefab: a cottage holding the house becomes Cottage.crprefab and an instance of it.
        Entity cottage = shell.CreateEmpty(Entity.Null);
        shell.Rename(cottage, "Cottage");
        shell.Reparent(house, cottage, -1);
        ulong cottageId = IdOf(cottage);
        // Create Prefab's dialog answered: outside Assets and over a file refused; the extension added.
        shell.CreatePrefabsAt([cottage], Path.Combine(Path.GetTempPath(), "Cottage.crprefab"));
        Check(!world.Has(cottage, Components.Of<PrefabInstance>()) && shell.Main.StatusBar.Text == "Prefabs go in the project's Assets",
            "a prefab outside the project's Assets is refused", shell.Main.StatusBar.Text);
        shell.CreatePrefabsAt([cottage], project.FileOf("Scenes/Cottage"));
        yield return 2;
        Check(File.Exists(project.FileOf("Scenes/Cottage.crprefab")) && shell.PrefabFolder == "Scenes",
            "a file chosen without its extension gets it, and its folder is remembered", shell.PrefabFolder ?? "none");
        shell.Commands.Find("Edit.Undo")!.Execute();
        yield return 2;
        cottage = Find(cottageId);
        File.WriteAllText(project.FileOf("Taken.crprefab"), "{}");
        shell.CreatePrefabsAt([cottage], project.FileOf("Taken.crprefab"));
        Check(!world.Has(cottage, Components.Of<PrefabInstance>()) && shell.Main.StatusBar.Text.Contains("exists already", StringComparison.Ordinal),
            "a prefab over a file is refused", shell.Main.StatusBar.Text);
        File.Delete(project.FileOf("Taken.crprefab"));
        shell.CreatePrefabsAt([cottage], project.FileOf("Cottage.crprefab"));
        yield return 2;
        AssetEntry? cottageAsset = shell.Database?.Find("Cottage.crprefab");
        house = SceneIds.ChildrenOf(world, cottage)[0];
        Check(cottageAsset is not null && File.Exists(project.FileOf("Cottage.crprefab")), "Create Prefab writes Cottage.crprefab");
        Check(world.Has(cottage, Components.Of<PrefabInstance>()) && world.Read<PrefabInstance>(cottage).Prefab == cottageAsset?.Id &&
              world.Read<PrefabInstance>(cottage).Outer.IsNull, "and the entity is an instance of it");
        Check(world.Read<PrefabInstance>(house).Outer.Equals(cottage), "the house in it is an instance inside it");
        string saved = Text(Prefab.Save(world, cottage, AssetId.None, shell.Prefabs));
        Check(saved.Contains("\"Prefab\"", StringComparison.Ordinal) && !saved.Contains("Overrides", StringComparison.Ordinal) &&
              !saved.Contains("AddedChildren", StringComparison.Ordinal), "it saves as the prefab, changing nothing", saved);
        shell.Commands.Find("Edit.Undo")!.Execute();
        yield return 2;
        cottage = Find(cottageId);
        Check(!File.Exists(project.FileOf("Cottage.crprefab")) && !cottage.IsNull && !world.Has(cottage, Components.Of<PrefabInstance>()),
            "undone, the file goes and the entity is plain");
        shell.Commands.Find("Edit.Redo")!.Execute();
        yield return 2;
        cottage = Find(cottageId);
        Check(File.Exists(project.FileOf("Cottage.crprefab")) && world.Has(cottage, Components.Of<PrefabInstance>()), "and redone");

        // A field applied to the prefab reaches another instance; the one applied from overrides nothing.
        selection.Set([cottage]);
        shell.Commands.Find("Edit.Duplicate")!.Execute();
        yield return 2;
        Entity other = selection.Selected;
        ulong otherId = IdOf(other);
        Entity otherHouse = SceneIds.ChildrenOf(world, other)[0];
        ulong otherHouseId = IdOf(otherHouse);
        SetField(shell, world, otherHouse, transform, "Scale", new JsonArray(2f, 2f, 2f));
        selection.Set([otherHouse]);
        yield return 2;
        FieldEditor? scale = FieldOf(inspector, transform, "Scale");
        Check(scale is { IsOverridden: true, Origin: "Overridden in Village" }, "a changed field is overridden in the scene",
            scale?.Origin ?? "no field");
        Menu menu = ApplyMenu(inspector, transform, "Scale");
        Check(Titles(menu) == "Apply to Prefab", "its menu applies it to the one prefab that can change", Titles(menu));
        shell.ApplyToPrefab(otherHouse, transform, "Scale", 0);
        yield return 2;
        Entity firstHouse = SceneIds.ChildrenOf(world, Find(cottageId))[0];
        Check(world.Read<LocalTransform>(firstHouse).Scale == new Vector3(2), "Apply to Prefab reaches the other instance");
        Check(FieldOf(inspector, transform, "Scale") is { IsOverridden: false }, "and the field isn't overridden any more");
        shell.Commands.Find("Edit.Undo")!.Execute();
        yield return 2;
        firstHouse = SceneIds.ChildrenOf(world, Find(cottageId))[0];
        Check(world.Read<LocalTransform>(firstHouse).Scale == Vector3.One &&
              world.Read<LocalTransform>(Find(otherHouseId)).Scale == new Vector3(2), "undone, the prefab and its instances are back");

        // Nested: the cottage in a street, a field applied to each level from a submenu.
        Entity street = shell.CreateEmpty(Entity.Null);
        shell.Rename(street, "Street");
        shell.Reparent(Find(cottageId), street, -1);
        ulong streetId = IdOf(street);
        shell.CreatePrefabsAt([street], project.FileOf("Street.crprefab"));
        yield return 2;
        Entity inner = SceneIds.ChildrenOf(world, SceneIds.ChildrenOf(world, Find(streetId))[0])[0];
        ulong innerId = IdOf(inner);
        Check(world.Read<PrefabInstance>(SceneIds.ChildrenOf(world, Find(streetId))[0]).Outer.Equals(Find(streetId)),
            "a prefab made of an instance holds it nested");
        SetField(shell, world, inner, transform, "Position", new JsonArray(1f, 2f, 3f));
        selection.Set([inner]);
        yield return 2;
        menu = ApplyMenu(inspector, transform, "Position");
        string levels = menu.Items.OfType<MenuItem>().FirstOrDefault()?.Submenu is { } each ? Titles(each) : "";
        Check(levels == "Apply to Street, Apply to Cottage", "nested, Apply offers each level, outermost first", levels);
        shell.ApplyToPrefab(inner, transform, "Position", 1);
        yield return 2;
        Check(world.Read<LocalTransform>(SceneIds.ChildrenOf(world, Find(otherId))[0]).Position == new Vector3(1, 2, 3),
            "applied to the Cottage, it reaches the cottage outside the street");
        Check(FieldOf(inspector, transform, "Position") is { IsOverridden: false, Origin: "From Cottage" },
            "and the Street doesn't override it: it's the Cottage's",
            FieldOf(inspector, transform, "Position")?.Origin ?? "no field");
        SetField(shell, world, Find(innerId), transform, "Position", new JsonArray(4f, 5f, 6f));
        shell.ApplyToPrefab(Find(innerId), transform, "Position", 0);
        selection.Set([Find(innerId)]);
        yield return 2;
        Check(FieldOf(inspector, transform, "Position") is { IsOverridden: false, Origin: "From Street" },
            "applied to the Street, its value comes from the Street", FieldOf(inspector, transform, "Position")?.Origin ?? "no field");
        Check(world.Read<LocalTransform>(SceneIds.ChildrenOf(world, Find(otherId))[0]).Position == new Vector3(1, 2, 3),
            "and the cottage outside keeps the Cottage's");

        // Delete inside an instance: saved as removed; Restore Removed brings it back.
        other = Find(otherId);
        otherHouse = Find(otherHouseId);
        selection.Set([otherHouse]);
        int undos = shell.History.UndoCount;
        shell.Commands.Find("Edit.Delete")!.Execute();
        yield return 2;
        Check(Find(otherHouseId).IsNull && shell.History.UndoCount == undos + 1, "Delete inside an instance deletes, as one step");
        Check(shell.RemovedCount(Find(otherId)) == 1 && Text(Scene.Save(world, shell.SceneId, shell.Prefabs)).Contains("\"Removed\": [",
            StringComparison.Ordinal), "the instance saves it as removed");
        Check(Titles(shell.EntityMenu(Find(otherId))).Contains("Restore Removed (1)", StringComparison.Ordinal),
            "its menu offers Restore Removed (1)", Titles(shell.EntityMenu(Find(otherId))));
        shell.RestoreRemoved(Find(otherId));
        yield return 2;
        Check(!Find(otherHouseId).IsNull && shell.RemovedCount(Find(otherId)) == 0, "Restore Removed brings it back");
        shell.Commands.Find("Edit.Undo")!.Execute();
        yield return 2;
        Check(Find(otherHouseId).IsNull, "undone, it's removed again");
        shell.Commands.Find("Edit.Undo")!.Execute();
        yield return 2;
        Check(!Find(otherHouseId).IsNull, "and the delete undoes");

        // Apply All Overrides: an entity added to an instance becomes the prefab's, in every instance.
        Entity chimney = shell.CreateEmpty(Find(otherId));
        shell.Rename(chimney, "Chimney");
        ulong chimneyId = IdOf(chimney);
        shell.ApplyOverrides(Find(otherId));
        yield return 2;
        string applied = File.ReadAllText(project.FileOf("Cottage.crprefab"));
        Check(applied.Contains("Chimney", StringComparison.Ordinal), "Apply All Overrides writes the added entity to the prefab");
        string instance = Text(Prefab.Save(world, Find(otherId), AssetId.None, shell.Prefabs));
        Check(!instance.Contains("AddedChildren", StringComparison.Ordinal) && !instance.Contains("Overrides", StringComparison.Ordinal),
            "the instance overrides nothing after", instance);
        Entity nestedCottage = SceneIds.ChildrenOf(world, Find(streetId))[0];
        Check(SceneIds.ChildrenOf(world, nestedCottage).Any(child => shell.LabelOf(child) == "Chimney"),
            "the cottage in the street has it too");
        // References to it follow it to the ID it takes as the prefab's.
        Entity moved = Find(PrefabIds.Derive(otherId, chimneyId));
        Check(shell.LabelOf(moved) == "Chimney" && world.ParentOf(moved).Equals(Find(otherId)),
            "it takes the ID the prefab gives it, where references now point", shell.LabelOf(moved));
        shell.Commands.Find("Edit.Undo")!.Execute();
        yield return 2;
        Check(!File.ReadAllText(project.FileOf("Cottage.crprefab")).Contains("Chimney", StringComparison.Ordinal) &&
              !Find(chimneyId).IsNull, "undone, the prefab is as it was and the entity added again");

        // Unpack Prefab: one level; what it held is outermost.
        selection.Set([Find(streetId)]);
        shell.Commands.Find("Hierarchy.UnpackPrefab")!.Execute();
        yield return 2;
        street = Find(streetId);
        Check(!world.Has(street, Components.Of<PrefabInstance>()) &&
              world.Read<PrefabInstance>(SceneIds.ChildrenOf(world, street)[0]).Outer.IsNull,
            "Unpack Prefab makes it plain, the cottage in it outermost");
        Check(SavesAsItLoads(shell, world), "the scene saves as it loads");
        shell.Commands.Find("Edit.Undo")!.Execute();
        yield return 2;
        Check(world.Has(Find(streetId), Components.Of<PrefabInstance>()), "undone, it's an instance again");

        // A row dragged into Assets becomes a prefab there.
        Entity barrel = shell.CreateEmpty(Entity.Null);
        shell.Rename(barrel, "Barrel");
        ulong barrelId = IdOf(barrel);
        selection.Set([barrel]);
        shell.OpenPanel("Assets");
        yield return 2;
        AssetsPanel assets = shell.Main.DockSpace.Panels.OfType<AssetsPanel>().Single();
        Vector2 from = V.Center(H.RowItem(tree, barrel.Value)), to = V.Center(assets) + new Vector2(assets.ActualSize.X / 2 - 24, assets.ActualSize.Y / 2 - 12); // clear of the tiles
        H.Send(root, V.Motion(from), V.Button(from, true), V.Motion(from + new Vector2(0, 12)), V.Motion(to));
        H.Send(root, V.Motion(to + new Vector2(1, 1)));
        Check(assets.DropLabel.Visibility == Visibility.Visible && assets.DropLabel.Text == $"Add to {Shown(assets.Folder)}",
            "over the Assets panel, a label names where it goes", assets.DropLabel.Text);
        H.Send(root, V.Button(to + new Vector2(1, 1), false));
        yield return 2;
        barrel = Find(barrelId);
        Check(File.Exists(project.FileOf(AssetPaths.Join(assets.Folder, "Barrel.crprefab"))) &&
              world.Has(barrel, Components.Of<PrefabInstance>()), "a row dragged into Assets becomes a prefab there");
        Check(SavesAsItLoads(shell, world), "and the scene still saves as it loads");
        Check(assets.DropLabel.Visibility == Visibility.Collapsed, "the label goes with the drop");
    }

    private static string Shown(string folder) => folder.Length == 0 ? "Assets" : "Assets/" + folder;

    private static string Text(byte[] bytes) => Encoding.UTF8.GetString(bytes);

    private static Entity EntityOf(ulong node) => new() { Value = node };

    private static void SetField(Shell shell, World world, Entity entity, string component, string field, JsonNode value)
    {
        JsonObject json = (JsonObject)SceneIds.Read(world, entity, component)!;
        json[field] = value;
        shell.SetComponent(entity, component, json, "Change");
    }

    private static FieldEditor? FieldOf(InspectorPanel inspector, string component, string field)
    {
        inspector.Update();
        return inspector.Sections.FirstOrDefault(section => section.Component == component)?.Editors
            .FirstOrDefault(editor => editor.Field.Name == field);
    }

    private static Menu ApplyMenu(InspectorPanel inspector, string component, string field)
    {
        ContextMenu menu = new();
        inspector.Sections.First(section => section.Component == component).AddApply(menu, field, "Apply to Prefab");
        return menu;
    }

    private static string Titles(Menu menu) => string.Join(", ", menu.Items.OfType<MenuItem>().Select(item => item.Title));

    // Saved, loaded into another world, and saved again: the same file.
    private static bool SavesAsItLoads(Shell shell, World world)
    {
        string first = Text(Scene.Save(world, shell.SceneId, shell.Prefabs));
        using World loaded = new();
        Scene.Load(loaded, Encoding.UTF8.GetBytes(first), prefabs: shell.Prefabs);
        return Text(Scene.Save(loaded, shell.SceneId, shell.Prefabs)) == first;
    }

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"PrefabEditingChecks: FAILED: {what} {detail}");
        }
    }
}
