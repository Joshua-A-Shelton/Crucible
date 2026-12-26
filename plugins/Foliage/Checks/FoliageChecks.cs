using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Assets.Importers;
using Crucible.Ecs;
using Crucible.Editor;
using Crucible.Loop;
using Crucible.Platform;
using Crucible.Scenes;
using Crucible.UI;
using H = Crucible.Editor.HierarchyChecks;
using V = Crucible.Editor.ViewportChecks;

namespace Crucible.Foliage.Editor;

/// <summary>
/// The Foliage plugin's brush and panel checking themselves (ADR 0183), for
/// CTest's launcher.jit.foliage: run with the Walker's project and
/// <c>--game-arg check-foliage=&lt;folder&gt;</c>. On a copy of the project
/// using only this plugin, with a ground and two plants made for it: a
/// <c>.crfoliage</c> made and its layers added, edited, renamed, and deleted
/// in the panel; a density map started full and empty; strokes that paint,
/// erase, smooth, and fill through the viewport's own input, the plants
/// following before the file is written; and each of it undone and redone.
/// The window is saved as foliage.png. Shipped beside the official plugin.
/// </summary>
internal sealed class FoliageChecks : OfficialPluginChecks
{
    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";

    public override void Start(Shell shell, FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-foliage", out string? folder))
        {
            return;
        }
        _folder = folder;
        _script = Script(shell).GetEnumerator();
        _wait = 3;
    }

    public override void Run(Shell shell, FrameContext context)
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
            ? $"FoliageChecks: all {_checks} checks passed"
            : $"FoliageChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script(Shell shell)
    {
        string source = Path.GetDirectoryName(AssetChecks.SourceProjectFile(shell)) ?? "";
        string copy = Path.Combine(Path.GetFullPath(_folder), "foliage-project");
        if (Directory.Exists(copy))
        {
            Directory.Delete(copy, recursive: true);
        }
        AssetChecks.CopyProject(source, copy, AssetChecks.IsWarm(shell));
        AssetChecks.LeaveOutLocalCode(copy, "Foliage");
        string field = Path.Combine(copy, "Assets", "Field");
        Directory.CreateDirectory(field);
        // Ground 20 units square, to be scaled to 40 m; plants a unit high.
        File.WriteAllText(Path.Combine(field, "Floor.gltf"), Model(
            [new(-10, 0, -10), new(-10, 0, 10), new(10, 0, 10), new(10, 0, -10)], Vector3.UnitY, new Vector3(0.2f, 0.15f, 0.1f)));
        File.WriteAllText(Path.Combine(field, "Grass.gltf"), Model(
            [new(-0.2f, 0, 0), new(0.2f, 0, 0), new(0.2f, 0.6f, 0), new(-0.2f, 0.6f, 0)], Vector3.UnitZ, new Vector3(0.1f, 0.6f, 0.1f)));
        File.WriteAllText(Path.Combine(field, "Flower.gltf"), Model(
            [new(-0.2f, 0, 0), new(0.2f, 0, 0), new(0.2f, 0.4f, 0), new(-0.2f, 0.4f, 0)], Vector3.UnitZ, new Vector3(0.8f, 0.1f, 0.3f)));
        // A game's own material, made of the plugin's parts.
        File.WriteAllText(Path.Combine(field, "Reed.slang"), """
            import crucible.material;
            import Foliage;

            public struct Reed : IMaterial, IVertexMaterial
            {
                public float widen = 0.02;
                public typealias Shading = FoliageToonShading;
                public float3 offset(VertexInput input) { return foliageSway(input, 0.05, 0.0) + foliageTrample(input, 0.5) + foliageWiden(input, widen); }
                public SurfaceData surface(SurfaceInput input)
                {
                    SurfaceData s = SurfaceData.defaults(input);
                    s.normal = foliageRounding(input, 1.0 - foliageSettle(input.position, 30.0));
                    return s;
                }
                public FoliageToonShading.Data shading(SurfaceInput input)
                {
                    FoliageToonShading.Data d;
                    d.toon = ToonData.defaults();
                    d.translucency = 0.5;
                    return d;
                }
            }
            """);
        shell.OpenProject(Path.Combine(copy, Path.GetFileName(AssetChecks.SourceProjectFile(shell))));
        shell.RestoreLayout(null);
        yield return 3;
        shell.NewScene();
        yield return 2;
        FoliageEditing editing = FoliageExtension.Current!;
        AssetId floor = Find(shell, "Field/Floor.gltf"), grass = Find(shell, "Field/Grass.gltf"), flower = Find(shell, "Field/Flower.gltf");
        Check(!floor.IsNone && !grass.IsNone && !flower.IsNone, "the check's models import");
        EditorContext editor = editing.Editor;
        Entity ground = editor.Scene.Create("Meadow");
        editor.Scene.Add(ground, new LocalTransform { Rotation = Quaternion.Identity, Scale = new Vector3(2) }, "Ground");
        editor.Scene.Add(ground, new MeshInstance { Model = floor }, "Ground");
        editor.Scene.Add(ground, new GroundCover(), "Ground");
        shell.Selection.Selected = ground;
        ViewportPanel viewport = shell.Windows.SelectMany(window => window.DockSpace.Panels).OfType<ViewportPanel>().First();
        viewport.View.Camera.Yaw = 0;
        viewport.View.Camera.Pitch = 1.2f;
        viewport.View.Camera.Pivot = Vector3.Zero;
        viewport.View.Camera.Distance = 25;
        UIRoot ui = shell.Main.Root;
        shell.OpenPanel("Viewport");
        yield return 10;

        // The tool's key opens its panel, beside the Inspector and not over the view.
        viewport.View.Focus();
        H.Send(ui, H.KeyDown(5, Keycode.B));
        yield return 3;
        FoliagePanel? panel = shell.Windows.SelectMany(window => window.DockSpace.Panels).OfType<FoliagePanel>().FirstOrDefault();
        Check(viewport.View.Tool?.Id == FoliageExtension.ToolId && panel is not null, "B turns on Paint Foliage and opens its panel");
        if (panel is null)
        {
            yield break;
        }
        Check(panel.Group != viewport.Group && panel.Group!.Panels.Any(beside => beside.Id == "Inspector") && panel.Group.ActivePanel == panel,
            "the panel is beside the Inspector, in front");

        Check(viewport.Group!.ActivePanel == viewport && viewport.View.IsFocused, "with the Viewport still in front, taking keys");

        // What grows, made and filled from the panel.
        int undo = shell.History.UndoCount;
        V.Click(ui, V.Center(ButtonNamed(panel, "New Foliage")));
        yield return 3;
        Check(!Cover(shell, ground).Foliage.IsNone && File.Exists(Path.Combine(copy, "Assets", "Meadow.crfoliage")) && shell.History.UndoCount == undo + 1,
            "New Foliage makes a file named after the ground and gives it to it, one undo step");
        Check(editing.Layers.Count == 0 && editing.Error.Length == 0, "with no layers yet", editing.Error);
        Check(panel.AddLayer(grass) && panel.AddLayer(flower) && editing.Layers.Select(layer => layer.Name).SequenceEqual(["Grass", "Flower"]) && panel.Selected == 1,
            "adding layers names them after their models, the new one selected");
        yield return Settle;
        panel.Select(0);
        yield return 2;
        uint thin = Plants();
        Check(thin > 5000, "a ground without a map grows everywhere", $"{thin} plants");
        AssetDatabase assets = shell.Database!;
        Check(assets.KindOf(Find(shell, "Field/Reed.slang")) == ShaderImporter.FileExtension && assets.ImportedFile(Find(shell, "Field/Reed.slang")) is not null,
            "a game's shader imports the plugin's functions");
        ComboBox material = (ComboBox)panel.Fields["Material"];
        int ready = material.Options.ToList().FindIndex(option => option.EndsWith("FoliagePbr.crmaterial", StringComparison.Ordinal));
        Check(ready > 0 && material.Options.Any(option => option.EndsWith("FoliageToon.crmaterial", StringComparison.Ordinal)), "the plugin's materials are there to choose",
            string.Join(", ", material.Options));
        Check(!material.Options.Any(option => option.StartsWith("SpriteEffects:", StringComparison.Ordinal)), "and no sprite materials", string.Join(", ", material.Options));
        material.SelectedIndex = ready;
        yield return Settle;
        Check(!editing.Layers[0].Material.IsNone && Plants() == thin, "and one chosen draws the same plants", $"{Plants()}");
        Check(Crucible.Foliage.Api.FoliageStats().Trampled == 0, "nothing's pressed down");
        Entity walker = shell.World.CreateEntity(Components.Of<Scenes.LocalTransform>(), Components.Of<Trampler>());
        shell.World.Set(walker, new Scenes.LocalTransform { Position = viewport.View.Camera.Pivot, Rotation = Quaternion.Identity, Scale = Vector3.One });
        shell.World.Set(walker, new Trampler());
        yield return 3;
        Check(shell.World.Read<Trampler>(walker) is { Radius: 0.5f, Recovery: 1.5f } && Crucible.Foliage.Api.FoliageStats().Trampled > 0,
            "a Trampler presses plants in the editor too");
        shell.World.Destroy(walker);
        yield return 2;
        Edit(ui, panel.Fields["Density"], "2");
        Check(editing.Layers[0].Density == 2, "typing a density saves it", $"{editing.Layers[0].Density}");
        Edit(ui, panel.Fields["MinScale"], "1.5");
        Check(editing.Layers[0] is { MinScale: 1.5f, MaxScale: 1.5f }, "a Min Scale above Max Scale takes it along");
        ((Toggle)panel.Fields["CastShadows"]).IsOn = true;
        Edit(ui, panel.Fields["Clumps/Size"], "3");
        Check(editing.Layers[0] is { CastShadows: true, Clumps.Size: 3 }, "and a checkbox and a clump's value");
        yield return 2;
        undo = shell.History.UndoCount;
        shell.Undo();
        shell.Undo();
        yield return 2;
        Check(editing.Layers[0] is { CastShadows: false, Clumps.Size: 2 } && !((Toggle)panel.Fields["CastShadows"]).IsOn && shell.History.UndoCount == undo - 2,
            "each edit is an undo step, and the panel follows");
        yield return Settle;
        uint thinner = Plants();
        Check(thinner < thin * 0.85, "fewer plants grow", $"{thin} to {thinner}");

        // Painting needs a map; the panel offers to start one.
        Vector2 middle = V.Center(viewport.View);
        undo = shell.History.UndoCount;
        Press(ui, viewport, middle, middle);
        yield return 2;
        Check(shell.History.UndoCount == undo && editor.Status.Contains("Start Full") && panel.OffersMap, "with no map a stroke only says how to start one", editor.Status);
        V.Click(ui, V.Center(ButtonNamed(panel, "Start Full")));
        yield return 3;
        string file = Path.Combine(copy, "Assets", "Meadow.crdensity");
        Check(File.Exists(file) && !panel.OffersMap && !Cover(shell, ground).Density.IsNone, "Start Full makes the ground's map");
        DensityData map = DensityData.Read(File.ReadAllBytes(file));
        Check(map is { Width: 80, Height: 80, TexelSize: 0.25f } && map.Layers.All(layer => layer.Texels.All(texel => texel == 255)),
            "two texels a meter whatever the ground's scale, all full", $"{map.Width} by {map.Height}");
        yield return Settle;
        Check(Plants() == thinner, "and nothing changes", $"{thinner} to {Plants()}");

        // Erased along a drag, both layers.
        editing.Size = 8;
        editing.Strength = 1;
        editing.Hardness = 0.8f;
        undo = shell.History.UndoCount;
        byte[] before = File.ReadAllBytes(file);
        Vector2 right = middle + new Vector2(60, 0);
        H.Send(ui, V.Motion(middle), Shifted(V.Button(middle, true)), V.Motion(right));
        yield return Settle;
        Check(Plants() < thinner && File.ReadAllBytes(file).AsSpan().SequenceEqual(before), "Shift-drag erases while it's held, before the file is written",
            $"{thinner} to {Plants()}");
        V.Save(shell.Main.Surface, Path.Combine(_folder, "foliage.png"));
        H.Send(ui, V.Button(right, false));
        yield return Settle;
        uint erased = Plants();
        DensityData after = DensityData.Read(File.ReadAllBytes(file));
        Check(after.Layers.All(layer => layer.Texels[40 * 80 + 40] == 0 && layer.Texels[0] == 255) && shell.History.UndoCount == undo + 1,
            "let go, the file has it, one undo step");
        shell.Undo();
        yield return Settle;
        Check(Plants() == thinner && Same(file, map), "undone, all of it is back", $"{Plants()}");
        shell.Redo();
        yield return Settle;
        Check(Plants() == erased && Same(file, after), "and redone, gone again", $"{Plants()}, not {erased}");

        // Only the ticked layers, painted back.
        editing.Tick("Flower", false);
        editing.Mode = BrushMode.Paint;
        Press(ui, viewport, middle, right);
        yield return Settle;
        after = DensityData.Read(File.ReadAllBytes(file));
        Check(after.Layer("Grass")![40 * 80 + 40] == 255 && after.Layer("Flower")![40 * 80 + 40] == 0, "a stroke changes only the ticked layers");
        editing.Tick("Flower", true);
        editing.Mode = BrushMode.Smooth;
        Press(ui, viewport, middle, right);
        yield return 2;
        after = DensityData.Read(File.ReadAllBytes(file));
        Check(after.Layer("Flower")!.Any(texel => texel is > 0 and < 255), "Smooth evens out an edge");
        editing.Mode = BrushMode.Fill;
        H.Send(ui, V.Motion(middle), Shifted(V.Button(middle, true)), V.Button(middle, false));
        yield return Settle;
        Check(Plants() == 0, "Fill with Shift clears the ground", $"{Plants()}");
        Press(ui, viewport, middle, middle);
        yield return Settle;
        Check(Plants() == thinner, "and Fill grows it all", $"{Plants()}");

        // Its size by key.
        viewport.View.Focus();
        H.Send(ui, H.KeyDown(48, ']'));
        Check(editing.Size > 8, "] makes the brush larger");
        H.Send(ui, H.KeyDown(47, '['));
        H.Send(ui, H.KeyDown(47, '['));
        Check(editing.Size < 8, "and [ smaller");

        // Renamed, the map keeps what was painted.
        editing.Mode = BrushMode.Paint;
        editing.Tick("Grass", false);
        H.Send(ui, V.Motion(middle), Shifted(V.Button(middle, true)), V.Button(middle, false));
        yield return 2;
        byte[] flowers = DensityData.Read(File.ReadAllBytes(file)).Layer("Flower")!;
        // Another scene, not open, whose ground has a map of its own.
        string elsewhere = Path.Combine(copy, "Assets", "Elsewhere.crdensity");
        File.Copy(file, elsewhere);
        shell.RefreshAssets();
        AssetId other = shell.Database!.Find("Elsewhere.crdensity")!.Id;
        using (World world = new())
        {
            Entity meadow = world.CreateEntity(Components.Of<LocalTransform>(), Components.Of<MeshInstance>(), Components.Of<GroundCover>());
            world.Set(meadow, LocalTransform.Identity);
            world.Set(meadow, Cover(shell, ground) with { Density = other });
            File.WriteAllBytes(Path.Combine(copy, "Assets", "Elsewhere.crscene"), Scene.Save(world, AssetId.New()));
        }
        shell.RefreshAssets();
        yield return 2;
        byte[]? Elsewhere(string layer) => DensityData.Read(File.ReadAllBytes(elsewhere)).Layer(layer);
        undo = shell.History.UndoCount;
        Check(editing.RenameLayer(1, "Poppy") && editing.Layers[1].Name == "Poppy" && shell.History.UndoCount == undo + 1, "a layer renamed, in one undo step");
        Check(DensityData.Read(File.ReadAllBytes(file)).Layer("Poppy")?.SequenceEqual(flowers) == true, "keeps its painting");
        Check(Elsewhere("Poppy")?.SequenceEqual(flowers) == true && Elsewhere("Flower") is null, "and in a scene that isn't open");
        Check(!editing.RenameLayer(1, "Grass"), "but not to a name that's taken");
        shell.Undo();
        yield return 2;
        Check(editing.Layers[1].Name == "Flower" && DensityData.Read(File.ReadAllBytes(file)).Layer("Flower")!.SequenceEqual(flowers), "undone with its painting");
        Check(Elsewhere("Flower")?.SequenceEqual(flowers) == true, "there too");
        undo = shell.History.UndoCount;
        Check(editing.DeleteLayer(1) && editing.Layers.Count == 1 && shell.History.UndoCount == undo + 1, "a layer deleted, in one undo step");
        Check(DensityData.Read(File.ReadAllBytes(file)).Layer("Flower") is null && Elsewhere("Flower") is null && Elsewhere("Grass") is not null,
            "with what was painted of it, in every scene");
        shell.Undo();
        yield return 2;
        Check(editing.Layers.Count == 2 && DensityData.Read(File.ReadAllBytes(file)).Layer("Flower")!.SequenceEqual(flowers) &&
              Elsewhere("Flower")?.SequenceEqual(flowers) == true, "and back, painting too");

        // A ground made without one, its map started empty; undone, its file
        // goes, and redone the ground still finds it.
        shell.Selection.Selected = ground;
        GroundCover bare = Cover(shell, ground) with { Density = AssetId.None };
        editor.Scene.Edit(ground, bare, "No Map");
        yield return 2;
        V.Click(ui, V.Center(ButtonNamed(panel, "Start Empty")));
        yield return Settle;
        AssetId second = Cover(shell, ground).Density;
        Check(File.Exists(Path.Combine(copy, "Assets", "Meadow 2.crdensity")) && Plants() == 0, "Start Empty makes another, with nothing growing", $"{Plants()}");
        editing.Tick("Grass", true);
        Press(ui, viewport, middle, middle);
        yield return Settle;
        uint patch = Plants();
        Check(patch is > 20 and < 2000, "a patch painted on it", $"{patch}");
        shell.Undo();
        shell.Undo();
        yield return 2;
        Check(!File.Exists(Path.Combine(copy, "Assets", "Meadow 2.crdensity")) && Cover(shell, ground).Density.IsNone, "undone, the map goes");
        shell.Redo();
        shell.Redo();
        yield return Settle;
        Check(Cover(shell, ground).Density == second && Plants() == patch, "and redone, it's back with its patch", $"{Plants()}, not {patch}");

        // A file of no ground's, made in the Assets panel and opened.
        editing.CreateFoliageAt("Field/New Foliage.crfoliage");
        yield return 2;
        AssetId lone = Find(shell, "Field/New Foliage.crfoliage");
        editing.Open(lone);
        yield return 2;
        Check(!lone.IsNone && editing.Foliage == lone && editing.Error.Length == 0 && editing.AddLayer(flower) && editing.Layers.Count == 1,
            "a file no ground grows opens alone, to edit");
        editing.Open(Cover(shell, ground).Foliage);
        yield return 2;
        Check(editing.Alone.IsNone && editing.Layers.Count == 2, "and one a ground grows, with its ground");

        // Move again: the panel stays.
        shell.ActivateTool("Scene.Move");
        yield return 2;
        Check(panel.Group is not null && editing.HasGround, "another tool leaves the panel open");
    }

    // Frames for a stroke's tiles to be placed again and uploaded.
    private const int Settle = 30;

    private static uint Plants() => Crucible.Foliage.Api.FoliageStats().Plants;

    private static GroundCover Cover(Shell shell, Entity ground) => shell.World.Read<GroundCover>(ground);

    private static AssetId Find(Shell shell, string path) => shell.Database?.Find(path)?.Id ?? AssetId.None;

    private static bool Same(string file, DensityData map) =>
        DensityData.Read(File.ReadAllBytes(file)) is var read &&
        read.Layers.Count == map.Layers.Count && read.Layers.Zip(map.Layers).All(pair => pair.First.Texels.SequenceEqual(pair.Second.Texels));

    private static void Press(UIRoot ui, ViewportPanel viewport, Vector2 from, Vector2 to)
    {
        viewport.View.Focus();
        H.Send(ui, V.Motion(from), V.Button(from, true), V.Motion(to), V.Button(to, false));
    }

    private static InputEvent Shifted(InputEvent e)
    {
        e.Modifiers = (uint)KeyModifiers.Shift;
        return e;
    }

    private static void Edit(UIRoot ui, UIElement field, string text)
    {
        TextField typed = (TextField)field;
        typed.Focus();
        typed.SelectAll();
        H.Type(ui, text);
        H.Send(ui, H.KeyDown(40, Keycode.Return));
    }

    private static Button ButtonNamed(UIElement within, string text) =>
        H.Descendants(within).OfType<Button>().First(button => button.Text == text);

    // One quad, facing a way, of one color.
    private static string Model(Vector3[] corners, Vector3 normal, Vector3 color)
    {
        using MemoryStream bytes = new();
        using (BinaryWriter writer = new(bytes, Encoding.UTF8, leaveOpen: true))
        {
            foreach (Vector3 v in (Vector3[])[.. corners, normal, normal, normal, normal])
            {
                writer.Write(v.X);
                writer.Write(v.Y);
                writer.Write(v.Z);
            }
            foreach (ushort index in (ushort[])[0, 1, 2, 0, 2, 3])
            {
                writer.Write(index);
            }
        }
        Vector3 low = corners.Aggregate(Vector3.Min), high = corners.Aggregate(Vector3.Max);
        return FormattableString.Invariant($$"""
            {
              "asset": { "version": "2.0" }, "scene": 0,
              "scenes": [{ "nodes": [0] }], "nodes": [{ "mesh": 0 }],
              "meshes": [{ "primitives": [{ "attributes": { "POSITION": 0, "NORMAL": 1 }, "indices": 2, "material": 0 }] }],
              "materials": [{ "doubleSided": true, "pbrMetallicRoughness": { "baseColorFactor": [{{color.X}}, {{color.Y}}, {{color.Z}}, 1], "metallicFactor": 0 } }],
              "accessors": [
                { "bufferView": 0, "componentType": 5126, "count": 4, "type": "VEC3", "min": [{{low.X}}, {{low.Y}}, {{low.Z}}], "max": [{{high.X}}, {{high.Y}}, {{high.Z}}] },
                { "bufferView": 1, "componentType": 5126, "count": 4, "type": "VEC3" },
                { "bufferView": 2, "componentType": 5123, "count": 6, "type": "SCALAR" }
              ],
              "bufferViews": [
                { "buffer": 0, "byteOffset": 0, "byteLength": 48 }, { "buffer": 0, "byteOffset": 48, "byteLength": 48 }, { "buffer": 0, "byteOffset": 96, "byteLength": 12 }
              ],
              "buffers": [{ "byteLength": 108, "uri": "data:application/octet-stream;base64,{{Convert.ToBase64String(bytes.ToArray())}}" }]
            }
            """);
    }

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"FoliageChecks: FAILED: {what} {detail}");
        }
    }
}
