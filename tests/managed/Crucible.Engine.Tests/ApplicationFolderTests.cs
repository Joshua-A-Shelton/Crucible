using Crucible.Hosting;

namespace Crucible.Tests;

// Where a macOS app bundle's files are (ADR 0181), as far as that's known
// without a Mac: finding them from a bundle is package_game's on one.
public class ApplicationFolderTests
{
    [Test]
    public async Task ABundlesExecutableFindsItsFilesInResources()
    {
        string contents = Path.Combine("Applications", "Walker.app", "Contents");
        await Assert.That(ApplicationFolder.InBundle(Path.Combine(contents, "MacOS"))).IsEqualTo(Path.Combine(contents, "Resources"));
        // The game launcher among the installed editor's files, and one in a build tree, are beside theirs.
        await Assert.That(ApplicationFolder.InBundle(Path.Combine(contents, "Resources"))).IsEqualTo(Path.Combine(contents, "Resources"));
        await Assert.That(ApplicationFolder.InBundle(Path.Combine("build", "MacOS"))).IsEqualTo(Path.Combine("build", "MacOS"));
    }
}
