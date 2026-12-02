using System.Globalization;
using System.Text.Json.Nodes;
using Crucible.Assets;

namespace Crucible.Editor;

/// <summary>A scene's recovery copy (ADR 0148): which scene, its file (none if never saved), its name, and when it was written.</summary>
internal sealed record RecoveryCopy(AssetId Scene, string? ScenePath, string Name, DateTime Written, string File)
{
    /// <summary>Older than its scene's file: saved since (here or elsewhere), so there's nothing to recover.</summary>
    public bool IsStale => ScenePath is { } path && System.IO.File.Exists(path) && System.IO.File.GetLastWriteTimeUtc(path) > Written;
}

/// <summary>
/// The open scene's unsaved state kept for recovery (ADR 0148), in the
/// project's <c>Cache/Recovery/</c>, never over the scene's own file:
/// <c>&lt;scene ID&gt;.crscene</c>, the scene as Save would write it, and
/// <c>&lt;scene ID&gt;.crrecovery</c> beside it (JSON: the scene's file,
/// relative to the project; its name; when). Written before Play and after
/// edits settle; discarded on Save, on Don't Save, and on a clean quit. A
/// crash leaves it, and the editor offers it when the scene opens again.
/// </summary>
internal static class SceneRecovery
{
    public const string InfoExtension = ".crrecovery";

    /// <summary>How long after the last edit it autosaves.</summary>
    public const double SettleSeconds = 2;

    /// <summary>The least time between autosaves.</summary>
    public const double MinimumInterval = 30;

    public static string Folder(Project project) => Path.Combine(project.CacheFolder, "Recovery");

    /// <summary>Writes a scene's copy, replacing its last.</summary>
    public static void Write(Project project, AssetId scene, string? scenePath, string name, ReadOnlySpan<byte> bytes, DateTime written)
    {
        string folder = Folder(project);
        Directory.CreateDirectory(folder);
        Files.WriteAtomically(Path.Combine(folder, scene + Crucible.Scenes.Scene.Extension), bytes);
        JsonObject info = new()
        {
            ["Scene"] = scenePath is null ? "" : Path.GetRelativePath(project.Root, scenePath).Replace('\\', '/'),
            ["Name"] = name,
            ["Written"] = written.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
        };
        Files.WriteAtomically(Path.Combine(folder, scene + InfoExtension), System.Text.Encoding.UTF8.GetBytes(info.ToJsonString()));
    }

    /// <summary>Every copy kept, newest first; ones that can't be read are left out.</summary>
    public static IReadOnlyList<RecoveryCopy> All(Project project)
    {
        string folder = Folder(project);
        if (!Directory.Exists(folder))
        {
            return [];
        }
        List<RecoveryCopy> copies = [];
        foreach (string infoFile in Directory.EnumerateFiles(folder, "*" + InfoExtension))
        {
            if (Read(project, infoFile) is { } copy)
            {
                copies.Add(copy);
            }
        }
        return [.. copies.OrderByDescending(copy => copy.Written)];
    }

    /// <summary>A scene's copy, if one is kept.</summary>
    public static RecoveryCopy? Find(Project project, AssetId scene)
    {
        string infoFile = Path.Combine(Folder(project), scene + InfoExtension);
        return File.Exists(infoFile) ? Read(project, infoFile) : null;
    }

    /// <summary>Removes a scene's copy, if one is kept.</summary>
    public static void Discard(Project project, AssetId scene)
    {
        foreach (string file in (string[])[scene + Crucible.Scenes.Scene.Extension, scene + InfoExtension])
        {
            string path = Path.Combine(Folder(project), file);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    private static RecoveryCopy? Read(Project project, string infoFile)
    {
        string sceneFile = Path.ChangeExtension(infoFile, Crucible.Scenes.Scene.Extension);
        if (!AssetId.TryParse(Path.GetFileNameWithoutExtension(infoFile), out AssetId scene) || !File.Exists(sceneFile))
        {
            return null;
        }
        try
        {
            if (JsonNode.Parse(File.ReadAllText(infoFile)) is not JsonObject info)
            {
                return null;
            }
            string relative = info["Scene"]?.GetValue<string>() ?? "";
            DateTime written = DateTime.Parse(info["Written"]?.GetValue<string>() ?? "", CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind);
            return new RecoveryCopy(scene, relative.Length == 0 ? null : Path.GetFullPath(Path.Combine(project.Root, relative)),
                info["Name"]?.GetValue<string>() ?? "Untitled", written.ToUniversalTime(), sceneFile);
        }
        catch (Exception exception) when (exception is System.Text.Json.JsonException or FormatException or InvalidOperationException or IOException)
        {
            return null;
        }
    }
}
