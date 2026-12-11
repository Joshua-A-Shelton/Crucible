using Crucible.Assets;
using Crucible.Assets.Importers;
using Crucible.Physics2D.Editor;

namespace Crucible.Tests;

// Layered archives (ADR 0143): a release kept, an update's patch holding
// what changed since it, and DLC holding what only it reaches.
public class LayeredArchiveTests
{
    internal static Project CopyWalker()
    {
        string walker = Environment.GetEnvironmentVariable("CRUCIBLE_WALKER_PROJECT")
            ?? throw new InvalidOperationException("CRUCIBLE_WALKER_PROJECT isn't set: run these tests through CTest");
        string root = Path.Combine(Path.GetTempPath(), "crucible-layers-" + Guid.NewGuid().ToString("N"));
        foreach (string file in Directory.GetFiles(walker, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(walker, file);
            if (relative.StartsWith("Cache", StringComparison.Ordinal) || relative.StartsWith("Build", StringComparison.Ordinal) ||
                relative.StartsWith("Releases", StringComparison.Ordinal))
            {
                continue;
            }
            string target = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        return Project.Open(Path.Combine(root, "Walker.crproject"));
    }

    internal static AssetDatabase Open(Project project) => AssetDatabase.Open(Project.Open(project.ProjectFilePath),
        [new TextureImporter(), new MeshImporter(), new AnimationStateMachineImporter(), new SoundImporter(), new ChainImporter()]);

    private static AssetId Id(AssetDatabase database, string path) =>
        database.Find(path)?.Id ?? throw new InvalidOperationException($"no {path}");

    private static AssetId Sub(AssetDatabase database, string path, string name) =>
        database.SubAssetsOf(Id(database, path)).Single(sub => sub.SubAssetName == name).Id;

    private static HashSet<AssetId> Ids(string archive) =>
        [.. ArchiveWriter.ReadIndex(File.ReadAllBytes(archive)).Select(entry => entry.Id)];

    private static void Save(Project project, Action<BuildSettings> change)
    {
        BuildSettings build = Project.Open(project.ProjectFilePath).Build;
        change(build);
        project.SaveBuild(build);
    }

    [Test]
    public async Task AnUpdatesPatchHoldsWhatChangedSinceTheRelease()
    {
        Project project = CopyWalker();
        try
        {
            AssetDatabase database = Open(project);
            CookResult released = new Cooker(database).Cook();
            await Assert.That(string.Join("; ", released.Errors)).IsEqualTo("");
            (ArchiveRole role, Version version, Guid build, Guid baseBuild) = ArchiveWriter.ReadHeader(File.ReadAllBytes(released.ArchivePath));
            await Assert.That(role).IsEqualTo(ArchiveRole.Game);
            await Assert.That(version).IsEqualTo(new Version(1, 0, 0));
            await Assert.That(baseBuild).IsEqualTo(Guid.Empty);

            // Kept as it shipped, with its record; once only.
            (string? folder, string? error) = ReleaseRecord.Mark(project);
            await Assert.That(error).IsNull();
            await Assert.That(folder).IsEqualTo(Path.Combine(project.ReleasesFolder, "1.0.0"));
            byte[] shipped = File.ReadAllBytes(Path.Combine(folder!, Cooker.ArchiveName));
            await Assert.That(shipped.AsSpan().SequenceEqual(File.ReadAllBytes(released.ArchivePath))).IsTrue();
            ReleaseRecord record = ReleaseRecord.Read(Path.Combine(folder!, ReleaseRecord.FileName));
            await Assert.That(record.BuildId).IsEqualTo(build);
            await Assert.That(record.Version).IsEqualTo(new Version(1, 0, 0));
            await Assert.That(record.Hashes.Count).IsEqualTo(released.AssetCount + 1); // and the settings
            await Assert.That(ReleaseRecord.Mark(project).Error).Contains("is kept already");

            // An update: the Level changed, and the Walk scene added.
            AssetId level = Id(database, "Scenes/Level.crscene");
            string levelFile = project.FileOf("Scenes/Level.crscene");
            File.WriteAllText(levelFile, File.ReadAllText(levelFile) + "\n");
            Save(project, build =>
            {
                build.Include.Add("Scenes/Walk.crscene");
                build.Version = "1.0.1";
                build.PatchFrom = "1.0.0";
            });
            database = Open(project);
            CookResult update = new Cooker(database).Cook();
            await Assert.That(string.Join("; ", update.Errors)).IsEqualTo("");

            // The release's archive as it shipped, and a patch of just what changed.
            await Assert.That(File.ReadAllBytes(update.ArchivePath).AsSpan().SequenceEqual(shipped)).IsTrue();
            string patchPath = Path.Combine(project.PackageDataFolder, GameArchives.PatchFile);
            HashSet<AssetId> patched = Ids(patchPath);
            HashSet<AssetId> added = [.. patched.Where(id => !record.Hashes.ContainsKey(id))];
            await Assert.That(patched.Contains(level)).IsTrue();
            await Assert.That(added.Contains(Id(database, "Scenes/Walk.crscene"))).IsTrue();
            await Assert.That(added.Contains(Sub(database, "Models/Walker.gltf", "Walk"))).IsTrue();
            // Nothing unchanged: only the Level was changed among the release's.
            await Assert.That(CookerTests.Sorted(patched.Except(added))).IsEqualTo(CookerTests.Sorted([level]));
            await Assert.That(update.Patched).IsEqualTo(patched.Count);
            await Assert.That(update.AssetCount).IsEqualTo(released.AssetCount + added.Count);
            (role, version, _, baseBuild) = ArchiveWriter.ReadHeader(File.ReadAllBytes(patchPath));
            await Assert.That(role).IsEqualTo(ArchiveRole.Patch);
            await Assert.That(version).IsEqualTo(new Version(1, 0, 1));
            await Assert.That(baseBuild).IsEqualTo(build);
            // Its scene lists are the whole game's, as it now is.
            await Assert.That(ArchiveWriter.ReadSceneAssets(File.ReadAllBytes(patchPath)).ContainsKey(level)).IsTrue();

            // An update's version must be newer; its release must be kept;
            // and an update isn't a release.
            Save(project, build => build.Version = "1.0.0");
            await Assert.That(string.Join("; ", new Cooker(Open(project)).Cook().Errors))
                .Contains("must be newer than the release it patches");
            Save(project, build => (build.Version, build.PatchFrom) = ("1.0.1", "0.9.0"));
            await Assert.That(string.Join("; ", new Cooker(Open(project)).Cook().Errors)).Contains("Patch From names release 0.9.0");
            Save(project, build => build.Version = "1.0");
            await Assert.That(string.Join("; ", new Cooker(Open(project)).Cook().Errors)).Contains("isn't major.minor.patch");
            await Assert.That(ReleaseRecord.Mark(project).Error).Contains("is an update");
        }
        finally
        {
            Directory.Delete(project.Root, recursive: true);
        }
    }

    [Test]
    public async Task ADlcHoldsWhatOnlyItReaches()
    {
        Project project = CopyWalker();
        try
        {
            Save(project, build => build.Dlc.Add(new DlcBuild { Name = "Walks", Scenes = [Id(Open(project), "Scenes/Walk.crscene")] }));
            AssetDatabase database = Open(project);
            CookResult result = new Cooker(database).Cook();
            await Assert.That(string.Join("; ", result.Errors)).IsEqualTo("");
            AssetId walk = Id(database, "Scenes/Walk.crscene");
            AssetId walker = Id(database, "Models/Walker.gltf");
            string dlcPath = Path.Combine(project.PackageDataFolder, GameArchives.DlcFolder, "Walks.crpak");
            HashSet<AssetId> dlc = Ids(dlcPath);
            HashSet<AssetId> game = Ids(result.ArchivePath);
            await Assert.That(dlc.Contains(walk) && dlc.Contains(Sub(database, "Models/Walker.gltf", "Walk"))).IsTrue();
            // The game's own stay in the game's archive, and the DLC's out of it.
            await Assert.That(dlc.Contains(walker)).IsFalse();
            await Assert.That(game.Overlaps(dlc)).IsFalse();
            await Assert.That(result.Dlc.Single()).IsEqualTo(("Walks", dlc.Count));
            (ArchiveRole role, Version version, _, _) = ArchiveWriter.ReadHeader(File.ReadAllBytes(dlcPath));
            await Assert.That(role).IsEqualTo(ArchiveRole.Dlc);
            await Assert.That(version).IsEqualTo(new Version(1, 0, 0));
            // Its scene's list has what it needs from the game too.
            await Assert.That(ArchiveWriter.ReadSceneAssets(File.ReadAllBytes(dlcPath))[walk]).Contains(walker);

            Save(project, build => build.Dlc.Add(new DlcBuild { Name = "Bad name!", Include = ["Scenes"] }));
            await Assert.That(string.Join("; ", new Cooker(Open(project)).Cook().Errors)).Contains("a DLC is named \"Bad name!\"");
        }
        finally
        {
            Directory.Delete(project.Root, recursive: true);
        }
    }
}
