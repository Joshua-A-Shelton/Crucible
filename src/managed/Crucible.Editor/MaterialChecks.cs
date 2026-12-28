using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Assets.Importers;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Render;
using Crucible.Serialization;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// Material editing checking itself (ADR 0170), on a copy of the Diorama's
/// project with a material shader added: Create > Material and a shader's
/// Create Material; the Inspector's rows and their hints; an edit written as
/// one undo step; a drag changing the loaded material as it moves, its
/// texture kept, and written once at the end; Revert; a type changed,
/// dropping what it doesn't have; and a material without a shader.
/// Run with <c>--game-arg check-materials=&lt;folder&gt;</c>.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class MaterialChecks : GameSystem
{
    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-materials", out string? folder))
        {
            Enabled = false;
            return;
        }
        _folder = folder;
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
            ? $"MaterialChecks: all {_checks} checks passed"
            : $"MaterialChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private const string Shader = """
        import crucible.material;

        public struct Brick : IMaterial
        {
            [Color] public float4 tint = float4(1, 0.5, 0.4, 1);
            [Range(0, 1)] [Tooltip("How rough the surface is")] public float roughness = 0.5;
            public TextureSlot albedo;
            [Header("Mortar")] [Limits(0, 8)] [Label("Lines")] public uint lines = 2;
            [ShownWhen("lines", "1, 2")] public float width = 0.05;
            public typealias Shading = ToonShading;

            public SurfaceData surface(SurfaceInput input)
            {
                SurfaceData s = SurfaceData.defaults(input);
                s.albedo = tint.rgb * albedo.sample(input.uv0, float4(1, 1, 1, 1)).rgb * (1 - width * lines);
                s.roughness = roughness;
                return s;
            }

            public ToonData shading(SurfaceInput input)
            {
                return ToonData.defaults();
            }
        }

        public struct Tile : IMaterial
        {
            public float4 tint = float4(1, 1, 1, 1);
            public typealias Shading = PbrShading;

            public SurfaceData surface(SurfaceInput input)
            {
                SurfaceData s = SurfaceData.defaults(input);
                s.albedo = tint.rgb;
                return s;
            }

            public PbrData shading(SurfaceInput input)
            {
                return PbrData.defaults();
            }
        }
        """;

    private const string SpriteShader = """
        import crucible.sprite;

        public struct Glint : ISpriteMaterial
        {
            [Color] public float4 shine = float4(1, 1, 0.6, 1);

            public float4 color(SpriteInput input)
            {
                return input.sampleSprite(input.uv) * input.tint + shine * input.data.x;
            }
        }
        """;

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        string copy = Path.Combine(Path.GetFullPath(_folder), "materials-project");
        AssetChecks.OpenCopy(shell, copy, null);
        foreach (int frame in Until(() => shell.Database is not null))
        {
            yield return frame;
        }
        AssetDatabase database = shell.Database!;
        Directory.CreateDirectory(Path.Combine(copy, "Assets", "Materials"));
        bool reloaded = false;
        shell.GameReloading += () => reloaded = true;
        File.WriteAllText(Path.Combine(copy, "Assets", "Materials", "Bricks.slang"), Shader);
        shell.RefreshAssets();
        AssetId shader = AssetId.None;
        foreach (int frame in Until(() => (shader = database.Find("Materials/Bricks.slang")?.Id ?? AssetId.None) != AssetId.None &&
                                          database.MaterialTypesOf(shader).Count == 2))
        {
            yield return frame;
        }
        Check(database.MaterialTypesOf(shader).Count == 2, "the shader imports with its two materials");

        // Create > Material lists the project's material types; a shader offers its own.
        string[] listed = [.. shell.MaterialCreateMenu((_, _) => { }).Items.OfType<MenuItem>().Select(item => item.Title)];
        Check(listed.Contains("Brick (Bricks.slang)") && listed.Contains("Tile (Bricks.slang)"),
            "Create > Material lists each material type with its shader", string.Join(", ", listed));
        Menu menu = new();
        shell.AddCreateMaterialItem(menu, database.Find(shader)!, (_, _) => { });
        MenuItem? offered = menu.Items.OfType<MenuItem>().FirstOrDefault(item => item.Title == "Create Material");
        Check(offered?.Submenu?.Items.OfType<MenuItem>().Select(item => item.Title).SequenceEqual(["Brick", "Tile"]) == true,
            "a shader with two materials offers Create Material with a choice of them");

        AssetsPanel assets = shell.Main.DockSpace.Panels.OfType<AssetsPanel>().Single();
        int undos = shell.History.UndoCount;
        assets.NewMaterial("Materials", shader, "Brick");
        yield return 2;
        HierarchyChecks.Send(shell.Main.Root, HierarchyChecks.KeyDown(40, Platform.Keycode.Return)); // the name as suggested
        yield return 1;
        const string path = "Materials/New Material.crmaterial";
        string file = Path.Combine(copy, "Assets", "Materials", "New Material.crmaterial");
        JsonObject? made = File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file)) as JsonObject : null;
        Check(made is not null && made.Select(pair => pair.Key).SequenceEqual(["$guid", "Shader", "Type"]) &&
              made["Shader"]?.GetValue<string>() == shader.ToString() && made["Type"]?.GetValue<string>() == "Brick",
            "it makes New Material.crmaterial naming the shader and type alone", made?.ToJsonString() ?? "no file");
        Check(shell.History.UndoCount == undos + 1 && shell.History.NextUndo?.Title == "Create Material",
            "as one undo step", shell.History.NextUndo?.Title ?? "none");
        shell.RefreshAssets();
        AssetId material = AssetId.None;
        foreach (int frame in Until(() => (material = database.Find(path)?.Id ?? AssetId.None) != AssetId.None &&
                                          database.ImportedFile(material) is not null))
        {
            yield return frame;
        }
        Check(database.ImportedFile(material) is not null, "the new material imports");

        // The Inspector: the material's settings, then its parameters with their hints.
        InspectorPanel inspector = shell.Main.DockSpace.Panels.OfType<InspectorPanel>().Single();
        shell.InspectedAsset = material;
        yield return 2;
        MaterialSection? section = inspector.Material;
        Check(section is not null, "selecting a material shows its section");
        if (section is null)
        {
            yield break;
        }
        Check(section.Settings.Select(editor => editor.Field.Name).SequenceEqual(["Shader", "Type", "AlphaMode", "AlphaCutoff", "DoubleSided"]),
            "its own settings come first", string.Join(", ", section.Settings.Select(editor => editor.Field.Name)));
        Check(section.Settings.Single(editor => editor.Field.Name == "AlphaCutoff").Visibility == Visibility.Collapsed,
            "Alpha Cutoff shows only for Mask");
        Check(section.Parameters.Select(editor => editor.Field.Name).SequenceEqual(["tint", "roughness", "albedo", "lines", "width"]),
            "then a row for each parameter, in the shader's order", string.Join(", ", section.Parameters.Select(editor => editor.Field.Name)));
        SerializedField Field(string name) => section.Parameters.Single(editor => editor.Field.Name == name).Field;
        Check(Field("tint").IsColor && Field("tint").Kind == FieldKind.Vector4, "[Color] makes a colour");
        Check(Field("roughness").ShowsSlider && Field("roughness").Min == 0 && Field("roughness").Max == 1 &&
              Field("roughness").Tooltip == "How rough the surface is", "[Range] a slider and [Tooltip] its help");
        Check(Field("lines").HasRange && !Field("lines").ShowsSlider && Field("lines").Label == "Lines" &&
              Field("lines").Header == "Mortar" && Field("lines").Kind == FieldKind.UInt32,
            "[Limits] bounds without a slider, [Label] and [Header] as components have them");
        Check(Field("albedo").Kind == FieldKind.AssetId && Field("albedo").AssetKinds.SequenceEqual([".crtexture"]),
            "a TextureSlot picks a texture");
        Check(section.ParameterValue("roughness")?.GetValue<float>() == 0.5f && !section.IsParameterSet("roughness"),
            "a parameter the file leaves out shows the shader's default");
        Check(section.Parameters.Single(editor => editor.Field.Name == "width").Visibility == Visibility.Visible,
            "[ShownWhen] shows a row while the other is one of its values");

        // An edit: written at once, as one undo step; undone, the file is as it was.
        string before = File.ReadAllText(file);
        undos = shell.History.UndoCount;
        section.EditParameter("lines", JsonValue.Create(0u));
        yield return 1;
        JsonObject? written = JsonNode.Parse(File.ReadAllText(file)) as JsonObject;
        Check(written?["Values"]?["lines"]?.GetValue<uint>() == 0 && shell.History.UndoCount == undos + 1,
            "an edit writes the file as one undo step", written?.ToJsonString() ?? "");
        Check(section.Parameters.Single(editor => editor.Field.Name == "width").Visibility == Visibility.Collapsed,
            "and a row shown only for other values hides");
        shell.Undo();
        yield return 2;
        Check(File.ReadAllText(file) == before, "undone, the file is as it was");

        // A texture, then a drag: the loaded material changes as it moves, its
        // texture kept, and the file is written once, at the end.
        AssetId grass = database.Find("Textures/Grass.png")?.Id ?? AssetId.None;
        section.EditParameter("albedo", JsonValue.Create(grass.ToString()));
        MaterialTypes.Type type = database.MaterialTypesOf(shader)[0];
        int roughnessAt = (int)type.Parameters.Single(parameter => parameter.Name == "roughness").Offset;
        int albedoAt = (int)type.Parameters.Single(parameter => parameter.Name == "albedo").Offset;
        MaterialHandle loaded = RenderAssets.AcquireMaterial(material);
        byte[] bytes = new byte[type.Size];
        uint Slot()
        {
            global::Crucible.Render.Api.MaterialParameters(loaded, bytes);
            return MemoryMarshal.Read<uint>(bytes.AsSpan(albedoAt));
        }
        foreach (int frame in Until(() => Slot() != 0))
        {
            yield return frame;
        }
        uint slot = Slot();
        Check(slot != 0, "a texture chosen reaches the loaded material once it imports");
        undos = shell.History.UndoCount;
        string unchanged = File.ReadAllText(file);
        section.BeginDrag();
        section.EditParameter("roughness", JsonValue.Create(0.3f));
        section.EditParameter("roughness", JsonValue.Create(0.2f));
        global::Crucible.Render.Api.MaterialParameters(loaded, bytes);
        Check(MemoryMarshal.Read<float>(bytes.AsSpan(roughnessAt)) == 0.2f, "a drag changes the loaded material as it moves");
        Check(MemoryMarshal.Read<uint>(bytes.AsSpan(albedoAt)) == slot, "keeping its texture");
        Check(File.ReadAllText(file) == unchanged && shell.History.UndoCount == undos, "the file waits for the drag to end");
        section.EndDrag();
        yield return 1;
        written = JsonNode.Parse(File.ReadAllText(file)) as JsonObject;
        Check(written?["Values"]?["roughness"]?.GetValue<float>() == 0.2f && shell.History.UndoCount == undos + 1,
            "then is written once, as one undo step", written?.ToJsonString() ?? "");

        // Revert: back to the shader's default, out of the file.
        section.RevertParameter("roughness");
        yield return 1;
        written = JsonNode.Parse(File.ReadAllText(file)) as JsonObject;
        Check(!section.IsParameterSet("roughness") && written?["Values"] is null,
            "Revert takes a parameter out of the file", written?.ToJsonString() ?? "");

        // Another type: what it doesn't have is dropped.
        section.EditParameter("tint", new JsonArray(1f, 0f, 0f, 1f));
        section.EditSetting("Type", JsonValue.Create("Tile"));
        yield return 2;
        written = JsonNode.Parse(File.ReadAllText(file)) as JsonObject;
        Check(written?["Type"]?.GetValue<string>() == "Tile" && written["Textures"] is null &&
              written["Values"]?["tint"] is not null,
            "a type changed keeps the values it has and drops the rest", written?.ToJsonString() ?? "");
        foreach (int frame in Until(() => section.Parameters.Count == 1))
        {
            yield return frame;
        }
        Check(section.Parameters.Select(editor => editor.Field.Name).SequenceEqual(["tint"]), "and shows the new type's rows");
        RenderAssets.ReleaseMaterial(loaded);

        // Sprite materials (ADR 0171): the SpriteEffects plugin's import and
        // are offered; a sprite type shows its blend mode alone; a material
        // changed to one loses the 3D settings; its thumbnail renders.
        AssetId flash = AssetId.None;
        foreach (int frame in Until(() => (flash = database.Find("SpriteEffects:Flash.crmaterial")?.Id ?? AssetId.None) != AssetId.None &&
                                          database.ImportedFile(flash) is not null))
        {
            yield return frame;
        }
        Check(database.ImportedFile(flash) is not null && shell.IsSpriteMaterial(flash),
            "the SpriteEffects plugin's materials import as sprite materials");
        Check(database.IsMaterialFor(flash, MaterialUse.Sprite) && !database.IsMaterialFor(flash, MaterialUse.Mesh) && !database.IsMaterialFor(flash, MaterialUse.Particle),
            "they work for sprites alone");
        Check(database.IsMaterialFor(material, MaterialUse.Mesh) && !database.IsMaterialFor(material, MaterialUse.Sprite) && !database.IsMaterialFor(material, MaterialUse.Particle) &&
              !database.IsMaterialFor(shader, MaterialUse.Mesh), "a 3D one for meshes alone, and a shader for nothing");

        // The shader's generated code reloads the game, which makes the
        // Inspector's rows again: after that, they stay.
        foreach (int frame in Until(() => reloaded))
        {
            yield return frame;
        }
        // The Inspector's lists have only what works, and what's chosen already.
        Entity picks = shell.CreateEmpty(Entity.Null);
        shell.SetComponent(picks, "Crucible.Scenes.MaterialOverride", new JsonObject { ["Material"] = flash.ToString() }, "Add Component");
        shell.SetComponent(picks, "Crucible.Render2D.Sprite", new JsonObject(), "Add Component");
        shell.InspectedAsset = AssetId.None;
        shell.Selection.Selected = picks;
        yield return 3;
        foreach ((string component, bool sprites) in ((string, bool)[])[("Crucible.Render2D.Sprite", true), ("Crucible.Scenes.MaterialOverride", false)])
        {
            ComboBox? box = PickerChecks.Box(inspector, component, "Material");
            box?.Focus();
            yield return 1;
            if (box is not null)
            {
                ViewportChecks.Click(box.Root!, ViewportChecks.Center(box));
            }
            yield return 1;
            string[] options = [.. box?.Options ?? []];
            box?.Popup.Close();
            yield return 1;
            Check(options.Contains("SpriteEffects:Dissolve.crmaterial") == sprites && options.Contains(path) != sprites && options.Contains("SpriteEffects:Flash.crmaterial"),
                $"{component}'s Material lists what works for it, and what's chosen", box is null ? "no list" : $"{box.Bounds} {string.Join(", ", options)}");
        }
        shell.Selection.Clear();
        shell.InspectedAsset = material;
        yield return 2;
        section = inspector.Material!;
        listed = [.. shell.MaterialCreateMenu((_, _) => { }).Items.OfType<MenuItem>().Select(item => item.Title)];
        Check(listed.Contains("SpriteFlash (SpriteEffects:SpriteEffects.slang)") && listed.Contains("SpriteDissolve (SpriteEffects:SpriteEffects.slang)"),
            "Create > Material offers its types", string.Join(", ", listed));
        File.WriteAllText(Path.Combine(copy, "Assets", "Materials", "Glint.slang"), SpriteShader);
        shell.RefreshAssets();
        AssetId glint = AssetId.None;
        foreach (int frame in Until(() => (glint = database.Find("Materials/Glint.slang")?.Id ?? AssetId.None) != AssetId.None &&
                                          database.MaterialTypesOf(glint).Count == 1))
        {
            yield return frame;
        }
        section.EditSetting("AlphaMode", JsonValue.Create("Mask"));
        section.EditSetting("Shader", JsonValue.Create(glint.ToString()));
        yield return 2;
        written = JsonNode.Parse(File.ReadAllText(file)) as JsonObject;
        Check(written?["Type"]?.GetValue<string>() == "Glint" && written["AlphaMode"] is null,
            "a material changed to a sprite type loses the 3D settings", written?.ToJsonString() ?? "");
        foreach (int frame in Until(() => section.Settings.Count == 3))
        {
            yield return frame;
        }
        Check(section.Settings.Select(editor => editor.Field.Name).SequenceEqual(["Shader", "Type", "BlendMode"]),
            "a sprite material shows its blend mode in place of them", string.Join(", ", section.Settings.Select(editor => editor.Field.Name)));
        section.EditSetting("BlendMode", JsonValue.Create("Additive"));
        yield return 1;
        written = JsonNode.Parse(File.ReadAllText(file)) as JsonObject;
        Check(written?["BlendMode"]?.GetValue<string>() == "Additive", "and writes it", written?.ToJsonString() ?? "");
        shell.RefreshAssets();
        long reimport = Environment.TickCount64;
        while (Environment.TickCount64 - reimport < 2000)
        {
            yield return 1;
        }
        Check(database.ImportedFile(material) is not null && shell.IsSpriteMaterial(material), "it imports as a sprite material");
        Thumbnail? thumbnail = shell.Thumbnails.Acquire(database.Find(material)!, "Material");
        foreach (int frame in Until(() => thumbnail?.Texture.Generation is not (null or 0)))
        {
            yield return frame;
        }
        Check(thumbnail?.Texture.Generation is not (null or 0), "its thumbnail renders on the editor's sprite");
        if (thumbnail is not null)
        {
            shell.Thumbnails.Release(thumbnail);
        }

        // One that moves its vertices (ADR 0183) shows how far; the others don't.
        File.WriteAllText(Path.Combine(copy, "Assets", "Materials", "Leaves.slang"), """
            import crucible.material;

            public struct Leaves : IMaterial, IVertexMaterial
            {
                public float sway = 0.1;
                public typealias Shading = ToonShading;
                public float3 offset(VertexInput input) { return input.wind * sway * input.height; }
                public SurfaceData surface(SurfaceInput input) { return SurfaceData.defaults(input); }
                public ToonData shading(SurfaceInput input) { return ToonData.defaults(); }
            }
            """);
        shell.RefreshAssets();
        AssetId leaves = AssetId.None;
        foreach (int frame in Until(() => (leaves = database.Find("Materials/Leaves.slang")?.Id ?? AssetId.None) != AssetId.None &&
                                          database.MaterialTypesOf(leaves).Count == 1))
        {
            yield return frame;
        }
        File.WriteAllText(Path.Combine(copy, "Assets", "Materials", "Tree.crmaterial"),
            $$"""{ "$guid": "{{AssetId.New()}}", "Shader": "{{leaves}}", "Type": "Leaves" }""");
        shell.RefreshAssets();
        AssetId tree = AssetId.None;
        foreach (int frame in Until(() => (tree = database.Find("Materials/Tree.crmaterial")?.Id ?? AssetId.None) != AssetId.None))
        {
            yield return frame;
        }
        shell.InspectedAsset = tree;
        yield return 2;
        string[] treeSettings = [.. inspector.Material?.Settings.Select(editor => editor.Field.Name) ?? []];
        Check(treeSettings.SequenceEqual(["Shader", "Type", "AlphaMode", "AlphaCutoff", "DoubleSided", "MaxOffset"]),
            "a material that moves its vertices shows its Max Offset", string.Join(", ", treeSettings));

        // A material naming no shader says so.
        File.WriteAllText(Path.Combine(copy, "Assets", "Materials", "Empty.crmaterial"), $$"""{ "$guid": "{{AssetId.New()}}" }""");
        shell.RefreshAssets();
        AssetId empty = AssetId.None;
        foreach (int frame in Until(() => (empty = database.Find("Materials/Empty.crmaterial")?.Id ?? AssetId.None) != AssetId.None))
        {
            yield return frame;
        }
        shell.InspectedAsset = empty;
        yield return 2;
        Check(inspector.Material?.Problem == "Choose a material shader" && inspector.Material.Parameters.Count == 0,
            "a material without a shader asks for one", inspector.Material?.Problem ?? "no section");
    }

    // Frames until the condition holds, at most 30 seconds.
    private static IEnumerable<int> Until(Func<bool> done)
    {
        long start = Environment.TickCount64;
        while (!done() && Environment.TickCount64 - start < 30000)
        {
            yield return 1;
        }
    }

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"MaterialChecks: FAILED: {what} {detail}");
        }
    }
}
