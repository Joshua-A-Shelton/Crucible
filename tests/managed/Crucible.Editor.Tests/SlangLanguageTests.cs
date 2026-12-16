namespace Crucible.Editor.Tests;

// Shaders' language (ADR 0177): what the editor colors, which colors get squares, and what it offers at the caret,
// read against Crucible's shader library as copied beside the tests.
public class SlangLanguageTests
{
    private const string Shader = """
        import crucible.material;

        #define TILES 4
        // A brick wall.
        public struct Brick : IMaterial
        {
            [Color] public float4 tint = float4(1, 0.5, 0.25, 1);
            [Range(0, 1)] public float roughness = 0.5f;
            public typealias Shading = PbrShading;

            public SurfaceData surface(SurfaceInput input)
            {
                SurfaceData s = SurfaceData.defaults(input);
                s.albedo = tint.rgb * float3(0.2, 0.3, 0.4) + float3(0, 0, 2);
                return s;
            }

            public PbrData shading(SurfaceInput input)
            {
                return PbrData.defaults();
            }
        }
        """;

    private static readonly SlangLanguage Language = new(Path.Combine(AppContext.BaseDirectory, "shaders"), null, null);

    [Test]
    public async Task EachPartIsColoredByWhatItIs()
    {
        CodeReading reading = Language.Read(Shader);
        CodeTokenKind? KindAt(string written) => reading.Tokens
            .Where(token => token.Start == Shader.IndexOf(written, StringComparison.Ordinal)).Select(token => (CodeTokenKind?)token.Kind).FirstOrDefault();
        await Assert.That(KindAt("import")).IsEqualTo(CodeTokenKind.Keyword);
        await Assert.That(KindAt("crucible.")).IsNull(); // a module's name: plain
        await Assert.That(KindAt("material;")).IsNull();
        await Assert.That(KindAt("#define")).IsEqualTo(CodeTokenKind.Preprocessor);
        await Assert.That(KindAt("// A brick")).IsEqualTo(CodeTokenKind.Comment);
        await Assert.That(KindAt("Brick :")).IsEqualTo(CodeTokenKind.Type); // the file's own
        await Assert.That(KindAt("IMaterial")).IsEqualTo(CodeTokenKind.Type); // the library's
        await Assert.That(KindAt("float4 tint")).IsEqualTo(CodeTokenKind.Type);
        await Assert.That(KindAt("Color]")).IsEqualTo(CodeTokenKind.Type); // an attribute
        await Assert.That(KindAt("0.5f")).IsEqualTo(CodeTokenKind.Number);
        await Assert.That(KindAt("defaults(input)")).IsEqualTo(CodeTokenKind.Function);
        await Assert.That(KindAt("albedo")).IsEqualTo(CodeTokenKind.Property);
        await Assert.That(reading.Tokens.Zip(reading.Tokens.Skip(1)).All(pair => pair.First.Start + pair.First.Length <= pair.Second.Start)).IsTrue();
    }

    [Test]
    public async Task VectorsOfNumbersFromZeroToOneHaveSquares()
    {
        CodeReading reading = Language.Read(Shader);
        // Not float3(0, 0, 2): beyond 1, it isn't a color.
        await Assert.That(Set(reading.Inlays.Select(inlay => inlay.Index)))
            .IsEqualTo(Set([Shader.IndexOf("float4(1, 0.5", StringComparison.Ordinal), Shader.IndexOf("float3(0.2", StringComparison.Ordinal)]));
        // Linear in the text, shown in sRGB: 0.5 linear is about 0.735.
        await Assert.That(reading.Inlays[0].Color.Y).IsEqualTo(0.735f).Within(0.01f);
    }

    [Test]
    public async Task NamesAreOfferedFromTheLanguageTheFileAndItsImports()
    {
        string[] all = Labels(Complete(Shader.Replace("return s;", "return |s;", StringComparison.Ordinal)));
        await Assert.That(all).Contains("saturate"); // an intrinsic
        await Assert.That(all).Contains("float3"); // a built-in type
        await Assert.That(all).Contains("Brick"); // the file's
        await Assert.That(all).Contains("tint"); // the struct's own field, inside its method
        await Assert.That(all).Contains("SurfaceInput"); // crucible.material's
        await Assert.That(all).Contains("return");
    }

    [Test]
    public async Task MembersAreOfferedForWhatANameWasDeclaredAs()
    {
        string marked = Shader.Replace("s.albedo =", "s.| =", StringComparison.Ordinal);
        await Assert.That(Labels(Complete(marked, asked: false))).Contains("albedo"); // SurfaceData s
        await Assert.That(Labels(Complete(Shader.Replace("SurfaceData.defaults", "SurfaceData.|", StringComparison.Ordinal)))).Contains("defaults");
        await Assert.That(Labels(Complete(Shader.Replace("tint.rgb", "tint.|", StringComparison.Ordinal)))).Contains("rgb"); // a float4
        await Assert.That(Labels(Complete(Shader.Replace("SurfaceData.defaults(input);", "SurfaceData.defaults(input.|);", StringComparison.Ordinal))))
            .Contains("uv0");
        // Through a member: SurfaceInput.normal is a float3.
        string[] chained = Labels(Complete(Shader.Replace("return s;", "return input.normal.|", StringComparison.Ordinal)));
        await Assert.That(chained).Contains("xyz");
        await Assert.That(chained).DoesNotContain("w");
    }

    [Test]
    public async Task ImportsAndAttributesAreOfferedWhereTheyGo()
    {
        string[] modules = Labels(Complete(Shader.Replace("import crucible.material;", "import crucible.|", StringComparison.Ordinal)));
        await Assert.That(modules).Contains("crucible.material");
        await Assert.That(modules).Contains("crucible.parameters");
        string[] attributes = Labels(Complete(Shader.Replace("[Range(0, 1)]", "[|", StringComparison.Ordinal), asked: false));
        await Assert.That(attributes).Contains("Range");
        await Assert.That(attributes).Contains("Tooltip");
    }

    [Test]
    public async Task TypingOpensTheListOnlyWhereItHelps()
    {
        // In a comment or a string, after one letter, or naming a new variable: nothing.
        await Assert.That(Complete("// sat|", asked: true)).IsNull();
        await Assert.That(Complete("void f() { s| }", asked: false)).IsNull();
        await Assert.That(Complete("void f() { float3 co| }", asked: false)).IsNull();
        await Assert.That(Complete("void f() { float3 co| }", asked: true)).IsNotNull();
        await Assert.That(Labels(Complete("void f() { return sat| }", asked: false))).Contains("saturate");
        await Assert.That(Complete("float x = 1.|", asked: true)).IsNull(); // a number's point
    }

    private static CodeCompletion? Complete(string marked, bool asked = true)
    {
        int caret = marked.IndexOf('|');
        return Language.Complete(marked.Remove(caret, 1), caret, asked);
    }

    private static string Set<T>(IEnumerable<T> items) => string.Join(", ", items.Select(item => item?.ToString()).Order(StringComparer.Ordinal));

    private static string[] Labels(CodeCompletion? completion) => completion is null ? [] : [.. completion.Choices.Select(choice => choice.Label)];
}
