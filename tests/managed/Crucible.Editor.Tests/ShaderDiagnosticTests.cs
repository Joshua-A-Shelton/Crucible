namespace Crucible.Editor.Tests;

// What the shader tab reads from Slang's diagnostics (ADR 0177).
public class ShaderDiagnosticTests
{
    private const string File = "/game/Assets/Materials/Brick.slang";

    [Test]
    public async Task SlangsDiagnosticsAreReadIntoLinesAndMessages()
    {
        const string errors = """
            the shader doesn't compile:
            error[E30015]: undefined identifier
              --> /game/Assets/Materials/Brick.slang:14:9
               |
            14 | undefinedThing; s.roughness = roughness;
               | ^^^^^^^^^^^^^^ undefined identifier 'undefinedThing'.
            ---'
            error[E30019]: expected an expression of type 'float'
              --> /game/Assets/Materials/Common.slang:3:5
            error[E39999]: import failed due to compilation error
            fatal error[E40003]: compilation ceased
            abort compilation: fatal error[E40003]: compilation ceased
            """;
        IReadOnlyList<ShaderDiagnostic> read = ShaderDiagnostic.Read(errors, "", File);
        await Assert.That(read.Count).IsEqualTo(4);
        await Assert.That(read[0]).IsEqualTo(new ShaderDiagnostic(true, 13, "undefined identifier 'undefinedThing'."));
        await Assert.That(read[1]).IsEqualTo(new ShaderDiagnostic(true, null, "Common.slang line 3: expected an expression of type 'float'"));
        await Assert.That(read[3].Message).IsEqualTo("compilation ceased");
    }

    [Test]
    public async Task TheOlderFormWarningsAndPlainTextAreReadToo()
    {
        IReadOnlyList<ShaderDiagnostic> read = ShaderDiagnostic.Read("", "C:\\game\\Brick.slang(7,2): warning 30081: implicit conversion", "C:\\game\\Brick.slang");
        await Assert.That(read.Single()).IsEqualTo(new ShaderDiagnostic(false, 6, "implicit conversion"));
        await Assert.That(ShaderDiagnostic.Read("Slang didn't start", "", File).Single()).IsEqualTo(new ShaderDiagnostic(true, null, "Slang didn't start"));
        await Assert.That(ShaderDiagnostic.Read("", "", File)).IsEmpty();
    }
}
