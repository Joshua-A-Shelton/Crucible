using Crucible.Assets;

namespace Crucible.Editor.Tests;

// A remote build's sending (ADR 0146): what's sent of a project, and the
// other machine's side of a send, deletions kept inside the project; and a
// machine for each platform in the editor's settings (ADR 0181).
public class RemoteBuildTests
{
    [Test]
    public async Task OnlyTheProjectsOwnFilesAreSentAndADeletionStaysInsideIt()
    {
        string root = Path.Combine(Path.GetTempPath(), "crucible-remote-" + Guid.NewGuid().ToString("N"));
        string outside = root + "-outside.txt";
        try
        {
            foreach (string file in (string[])["Walker.crproject", "Assets/Scenes/Level.crscene", "Code/Route.cs", "Cache/stamps.json",
                         "Build/Linux/JIT/Walker", ".git/HEAD", "Assets/.hidden", "Assets/Rock.png.tmp-1-2", RemoteBuild.SyncFile])
            {
                string path = Path.Combine(root, file);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, file);
            }
            Dictionary<string, string> files = RemoteBuild.Files(root);
            await Assert.That(string.Join(",", files.Keys.Order(StringComparer.Ordinal)))
                .IsEqualTo("Assets/Scenes/Level.crscene,Code/Route.cs,Walker.crproject");
            await Assert.That(files["Code/Route.cs"]).IsNotEqualTo(files["Walker.crproject"]);

            // There: what the send lists as deleted goes, but nothing outside the project.
            File.WriteAllText(outside, "keep");
            string sync = Path.Combine(root, RemoteBuild.SyncFolder);
            Directory.CreateDirectory(sync);
            File.WriteAllText(Path.Combine(sync, "delete.txt"), $"Code/Route.cs\n../{Path.GetFileName(outside)}\nMissing.txt\n");
            File.WriteAllText(Path.Combine(sync, RemoteBuild.SyncFile), "{\"Walker.crproject\":\"x\"}");
            RemoteBuild.Apply(root);
            await Assert.That(File.Exists(Path.Combine(root, "Code", "Route.cs"))).IsFalse();
            await Assert.That(File.Exists(outside)).IsTrue();
            await Assert.That(File.ReadAllText(Path.Combine(root, RemoteBuild.SyncFile))).IsEqualTo("{\"Walker.crproject\":\"x\"}");
            await Assert.That(Directory.Exists(sync)).IsFalse();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            File.Delete(outside);
        }
    }

    [Test]
    public async Task EachPlatformKeepsItsOwnMachineAndTheOldOneIsTheOtherPlatforms()
    {
        string path = Path.Combine(Path.GetTempPath(), "crucible-machines-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            EditorSettings settings = new();
            settings.RemoteMachines[PackagePlatform.Windows] = new RemoteMachine { Host = "josh@pc", Editor = "Crucible.exe" };
            settings.RemoteMachines[PackagePlatform.MacOS] = new RemoteMachine { Host = "josh@mac", Editor = "crucible", Folder = "builds" };
            settings.Save(path);
            EditorSettings loaded = EditorSettings.Load(path);
            await Assert.That(loaded.RemoteMachines.Count).IsEqualTo(2);
            await Assert.That(loaded.RemoteMachines[PackagePlatform.Windows].Host).IsEqualTo("josh@pc");
            await Assert.That(loaded.RemoteMachines[PackagePlatform.Windows].Folder).IsEqualTo(RemoteMachine.DefaultFolder);
            await Assert.That(loaded.RemoteMachines[PackagePlatform.MacOS].Editor).IsEqualTo("crucible");
            await Assert.That(loaded.RemoteMachines[PackagePlatform.MacOS].Folder).IsEqualTo("builds");

            // Settings from before macOS: their one machine is the other of Linux and Windows.
            File.WriteAllText(path, "{\"RemoteMachine\":{\"Host\":\"wsl\",\"Editor\":\"crucible\",\"Folder\":\"crucible-builds\"}}");
            EditorSettings old = EditorSettings.Load(path);
            if (Project.ThisPlatform == PackagePlatform.MacOS)
            {
                await Assert.That(old.RemoteMachines.Count).IsEqualTo(0);
            }
            else
            {
                PackagePlatform other = Project.ThisPlatform == PackagePlatform.Linux ? PackagePlatform.Windows : PackagePlatform.Linux;
                await Assert.That(old.RemoteMachines.Keys.Single()).IsEqualTo(other);
                await Assert.That(old.RemoteMachines[other].Host).IsEqualTo("wsl");
            }
        }
        finally
        {
            File.Delete(path);
        }
    }
}
