using System.Numerics;
using Crucible.Assets;
using Crucible.Loop;
using Crucible.Platform;
using Crucible.UI;
using H = Crucible.Editor.HierarchyChecks;
using V = Crucible.Editor.ViewportChecks;

namespace Crucible.Editor;

/// <summary>
/// The shader tab checking itself (ADR 0177), run by the
/// <c>launcher.jit.shader</c> test with <c>--game-arg check-shader=&lt;folder&gt;</c>:
/// in a copy of the Diorama's project, a material shader opened from its
/// asset in its tab, highlighted; compiled as typed, a mistake's line marked
/// and said, gone once undone; completion of a struct's members and an
/// intrinsic; a color's square and its picker; saved as typed; Create >
/// Shader's file opened and compiling, numbered when taken. The window is
/// saved as shader.png with the completion list open.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class ShaderWorkspaceChecks : GameSystem
{
    private const int ScancodeReturn = 40, ScancodeEscape = 41;

    private const string Source = """
        import crucible.material;

        // A brick wall, tinted.
        public struct Brick : IMaterial
        {
            [Color] public float4 tint = float4(1, 0.5, 0.25, 1);
            [Range(0, 1)] public float roughness = 0.5;
            public typealias Shading = PbrShading;

            public SurfaceData surface(SurfaceInput input)
            {
                SurfaceData s = SurfaceData.defaults(input);
                s.albedo = tint.rgb;
                s.roughness = roughness;
                return s;
            }

            public PbrData shading(SurfaceInput input)
            {
                return PbrData.defaults();
            }
        }

        """;

    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-shader", out string? folder))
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
            ? $"ShaderWorkspaceChecks: all {_checks} checks passed"
            : $"ShaderWorkspaceChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        AssetChecks.OpenCopy(shell, Path.Combine(Path.GetFullPath(_folder), "shader-project"), Path.Combine("Assets", "Scenes", "Village.crscene"));
        shell.RestoreLayout(null);
        yield return 3;
        Project project = shell.Project!;
        AssetDatabase database = shell.Database!;
        UIRoot root = shell.Main.Root;
        string file = Path.Combine(project.AssetsFolder, "Materials", "Brick.slang");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, Source);
        shell.RefreshAssets();
        AssetEntry? entry = null;
        for (int i = 0; i < 600 && (entry = database.Find("Materials/Brick.slang")) is null; ++i)
        {
            yield return 1;
        }
        Check(entry is { Importer: "Shader" } && shell.EditorsFor(entry).Any(editor => editor.Id == ShaderWorkspace.WorkspaceKey),
            "a shader asset has Edit Shader among its editors", entry?.Importer ?? "not found");
        if (entry is null)
        {
            yield break;
        }

        // Opened from the asset: its text, highlighted, nothing unsaved.
        shell.OpenAsset(entry, ShaderWorkspace.WorkspaceKey);
        yield return 3;
        ShaderWorkspace? tab = shell.Workspaces.OfType<ShaderWorkspace>().FirstOrDefault(workspace => workspace.Asset == entry.Id);
        Check(tab is { IsLoaded: true, IsDirty: false } && tab.Editor.Text == Source, "the asset opens in its tab as its text, nothing unsaved");
        if (tab is null)
        {
            yield break;
        }
        CodeEditor editor = tab.Editor;
        int surfaceInput = Source.IndexOf("SurfaceInput", StringComparison.Ordinal);
        Check(editor.Reading.Tokens.Any(token => token.Start == surfaceInput && token.Kind == CodeTokenKind.Type) &&
              editor.Reading.Tokens.Any(token => token.Kind == CodeTokenKind.Comment),
            "it's highlighted, the library's types known");

        // Compiled once typing pauses: clean; a mistake marks its line, undoing clears it.
        foreach (int frame in Compiled(tab))
        {
            yield return frame;
        }
        Check(tab.Diagnostics.All(each => !each.IsError) && editor.ErrorLine is null && !tab.Problem.StartsWith("Line", StringComparison.Ordinal) ||
              tab.Problem.Contains("warning", StringComparison.Ordinal),
            "the shader compiles cleanly as it is", tab.Problem);
        int roughnessLine = Source.IndexOf("s.roughness = roughness;", StringComparison.Ordinal);
        editor.SelectAt(roughnessLine);
        H.Type(root, "undefinedThing; ");
        H.Send(root, H.KeyDown(ScancodeEscape, Keycode.Escape)); // whatever the typing listed
        foreach (int frame in Compiled(tab))
        {
            yield return frame;
        }
        int line = ThemeText.LineOf(Source, roughnessLine);
        Check(editor.ErrorLine == line && tab.Problem.StartsWith($"Line {line + 1}:", StringComparison.Ordinal) &&
              tab.Problem.Contains("undefinedThing", StringComparison.Ordinal),
            "a mistake typed is marked on its line and said, once typing pauses", $"{editor.ErrorLine}: {tab.Problem}");
        UndoTo(editor, Source);
        foreach (int frame in Compiled(tab))
        {
            yield return frame;
        }
        Check(editor.Text == Source && editor.ErrorLine is null && !tab.Problem.Contains("undefinedThing", StringComparison.Ordinal),
            "undoing it clears the mark", tab.Problem);

        // Completion: a struct's members after '.', an intrinsic as typed; Enter writes the choice.
        int albedo = Source.IndexOf("s.albedo", StringComparison.Ordinal);
        editor.SelectAt(albedo);
        H.Type(root, "s.");
        yield return 1;
        Check(editor.Completions.Any(choice => choice.Label == "albedo" && choice.Detail == "float3") &&
              editor.Completions.Any(choice => choice.Label == "emissive"),
            "'.' after a SurfaceData lists its fields, with their types",
            string.Join(" | ", editor.Completions.Select(choice => $"{choice.Label} ({choice.Detail})")));
        H.Type(root, "emi");
        yield return 2;
        V.Save(shell.Main.Surface, Path.Combine(_folder, "shader.png"));
        H.Send(root, H.KeyDown(ScancodeReturn, Keycode.Return));
        yield return 1;
        Check(editor.Text.Contains("s.emissive", StringComparison.Ordinal) && editor.Completions.Count == 0, "Enter writes it");
        H.Type(root, " = sat");
        yield return 1;
        Check(editor.Completions.Count > 0 && editor.Completions[0].Label == "saturate", "typing lists the intrinsics starting so",
            string.Join(" | ", editor.Completions.Take(5).Select(choice => choice.Label)));
        H.Send(root, H.KeyDown(ScancodeEscape, Keycode.Escape));
        UndoTo(editor, Source);
        yield return 1;
        Check(editor.Text == Source, "and it all undoes");

        // The tint's square: the picker writes linear numbers back, one undo step.
        editor.Scroll.Offset = Vector2.Zero;
        yield return 2;
        CodeInlay? tint = editor.Reading.Inlays.FirstOrDefault(inlay => inlay.Index == Source.IndexOf("float4(1, 0.5", StringComparison.Ordinal));
        Check(tint is not null && MathF.Abs(tint.Color.Y - 0.735f) < 0.01f, "a float4 of numbers has a square, shown in sRGB");
        if (tint is not null && editor.InlayBounds(tint) is { } square)
        {
            V.Click(root, new Vector2(square.X + square.Width / 2, square.Y + square.Height / 2));
        }
        yield return 2;
        ColorPicker? picker = editor.Picker;
        Check(picker is { HasAlpha: true }, "its square opens the picker, with alpha");
        picker?.PickHue(0.66f);
        yield return 1;
        Check(!editor.Text.Contains("float4(1, 0.5, 0.25, 1)", StringComparison.Ordinal) &&
              System.Text.RegularExpressions.Regex.IsMatch(editor.Text, @"tint = float4\([0-9.]+, [0-9.]+, [0-9.]+, 1\);"),
            "picking writes the color as linear numbers", editor.Text.Split('\n')[5]);
        picker?.Close();
        yield return 1;
        editor.Undo();
        yield return 1;
        Check(editor.Text == Source, "and it undoes as one step", editor.Text.Split('\n')[5]);

        // Saved as typed: the file has the text, nothing unsaved.
        editor.SelectAt(0);
        H.Type(root, "// Saved.\n");
        Check(tab.IsDirty, "typing leaves it unsaved");
        Check(tab.Save() && !tab.IsDirty && File.ReadAllText(file) == "// Saved.\n" + Source, "Save writes the text as it is");
        yield return 2;
        tab.Closed();

        // Create > Shader: a material named after the file, opened in its tab, compiling cleanly; a second is numbered.
        string? made = shell.CreateShader(shell.FreeAssetPath("Materials", "New Shader.slang"));
        yield return 3;
        AssetEntry? created = made is null ? null : database.Find(made);
        ShaderWorkspace? fresh = created is null ? null
            : shell.Workspaces.OfType<ShaderWorkspace>().FirstOrDefault(workspace => workspace.Asset == created.Id);
        Check(made == "Materials/New Shader.slang" && created is { Importer: "Shader" } && fresh is { IsLoaded: true, IsDirty: false } &&
              fresh.Editor.Text.Contains("public struct NewShader : IMaterial", StringComparison.Ordinal),
            "Create > Shader makes New Shader.slang, a material named after it, open in its tab", made ?? "none");
        if (fresh is not null)
        {
            foreach (int frame in Compiled(fresh))
            {
                yield return frame;
            }
            Check(fresh.Diagnostics.All(each => !each.IsError), "and it compiles as made", fresh.Problem);
            fresh.Closed();
        }
        string? second = shell.CreateShader(shell.FreeAssetPath("Materials", "New Shader.slang"));
        yield return 3;
        Check(second == "Materials/New Shader 2.slang" &&
              File.ReadAllText(project.FileOf(second)).Contains("public struct NewShader2 : IMaterial", StringComparison.Ordinal),
            "a second is numbered, its material too", second ?? "none");
        foreach (ShaderWorkspace open in shell.Workspaces.OfType<ShaderWorkspace>().ToList())
        {
            open.Closed();
        }
    }

    // Waits for the tab to have compiled the editor's text.
    private static IEnumerable<int> Compiled(ShaderWorkspace tab)
    {
        for (int i = 0; i < 600 && tab.CompiledText != tab.Editor.Text; ++i)
        {
            yield return 1;
        }
    }

    private static void UndoTo(CodeEditor editor, string text)
    {
        for (int i = 0; i < 20 && editor.Text != text && editor.Undo(); ++i)
        {
        }
    }

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"ShaderWorkspaceChecks: FAILED: {what} {detail}");
        }
    }
}
