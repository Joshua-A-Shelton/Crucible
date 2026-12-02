using Crucible.Assets;

namespace Crucible.Editor.Tests;

// Recovery copies (ADR 0148): kept in the project's Cache by the scene's
// ID, found again with the scene's file and when, replaced, discarded, and
// seen as stale once the scene is saved after them.
public class SceneRecoveryTests
{
    [Test]
    public async Task CopiesAreKeptByTheScenesIdAndFoundAgainUntilDiscarded()
    {
        string root = Path.Combine(Path.GetTempPath(), "crucible-recovery-" + Guid.NewGuid().ToString("N"));
        try
        {
            Project project = Project.Create(root, "Recovering");
            string level = Path.Combine(project.AssetsFolder, "Scenes", "Level.crscene");
            Directory.CreateDirectory(Path.GetDirectoryName(level)!);
            File.WriteAllText(level, "{}");
            AssetId saved = AssetId.New(), untitled = AssetId.New();
            DateTime earlier = DateTime.UtcNow.AddMinutes(-5);
            DateTime later = DateTime.UtcNow.AddMinutes(5);

            SceneRecovery.Write(project, untitled, null, "Untitled", "{\"untitled\":1}"u8, earlier);
            SceneRecovery.Write(project, saved, level, "Level.crscene", "{\"v\":1}"u8, later);
            SceneRecovery.Write(project, saved, level, "Level.crscene", "{\"v\":2}"u8, later); // replaced
            await Assert.That(Directory.GetFiles(SceneRecovery.Folder(project)).Length).IsEqualTo(4);

            RecoveryCopy? copy = SceneRecovery.Find(project, saved);
            await Assert.That(copy).IsNotNull();
            await Assert.That(copy!.ScenePath).IsEqualTo(Path.GetFullPath(level));
            await Assert.That(copy.Name).IsEqualTo("Level.crscene");
            await Assert.That(File.ReadAllText(copy.File)).IsEqualTo("{\"v\":2}");
            await Assert.That(copy.IsStale).IsFalse(); // newer than the file
            await Assert.That(string.Join(",", SceneRecovery.All(project).Select(found => found.Name))).IsEqualTo("Level.crscene,Untitled");
            RecoveryCopy? never = SceneRecovery.Find(project, untitled);
            await Assert.That(never!.ScenePath).IsNull();
            await Assert.That(never.IsStale).IsFalse();

            // Saved after the copy: stale.
            SceneRecovery.Write(project, saved, level, "Level.crscene", "{\"v\":3}"u8, earlier);
            await Assert.That(SceneRecovery.Find(project, saved)!.IsStale).IsTrue();

            // A damaged copy is left out; discarding removes both files.
            File.WriteAllText(Path.Combine(SceneRecovery.Folder(project), AssetId.New() + SceneRecovery.InfoExtension), "{ not json");
            await Assert.That(SceneRecovery.All(project).Count).IsEqualTo(2);
            SceneRecovery.Discard(project, saved);
            await Assert.That(SceneRecovery.Find(project, saved)).IsNull();
            await Assert.That(SceneRecovery.All(project).Count).IsEqualTo(1);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
