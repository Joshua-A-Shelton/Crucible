using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Scenes;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// A prefab edited on its own (ADR 0150, 0151): its tab, "Prefab:
/// House.crprefab", shows it alone at the origin in a world of its own,
/// with the preview's lights. It's a document: clicked in, the Hierarchy,
/// Inspector, tools, and Edit commands act on it; Ctrl+S writes the file,
/// and the open scene's instances follow. Opened by Open Prefab on an
/// instance or a <c>.crprefab</c> double-clicked, one tab per prefab.
/// </summary>
internal sealed class PrefabWorkspace : Workspace
{
    /// <summary>The workspace's ID, as registered.</summary>
    internal const string WorkspaceKey = "Prefab";

    private readonly PreviewView _preview;
    private int _frameIn = -1;

    public PrefabWorkspace(Shell shell) : base(TitleOf(shell, Opening?.Asset ?? AssetId.None))
    {
        string path = shell.Database?.Find(Asset)?.Path ?? "";
        // Its world: a preview's, which the editor ticks (transforms placed,
        // loads published) and frees with the tab; not shown itself.
        _preview = new PreviewView(shell) { Visibility = Visibility.Collapsed, IsRunning = false };
        View = new SceneView(shell) { World = _preview.World, Tool = shell.DefaultTool };
        AnchorPanel center = new();
        AnchorPanel.SetAnchors(View, Anchors.Fill);
        center.Add(View);
        center.Add(_preview);
        Arrange(null, center);
        if (path.Length > 0 && Load(shell, path))
        {
            Document = new PrefabDocument(shell, Asset, path, _preview.World);
            _frameIn = 2;
        }
    }

    /// <summary>Its view of the prefab.</summary>
    public SceneView View { get; }

    /// <summary>One tab per prefab.</summary>
    public override bool AllowsSeveral => true;

    // While its file is in the project and could be read.
    public override bool KeepOpen() => Document is not null && base.KeepOpen();

    public override void Tick()
    {
        // Framed once it's placed: a couple of frames after opening.
        if (_frameIn >= 0 && _frameIn-- == 0)
        {
            (System.Numerics.Vector3 min, System.Numerics.Vector3 max) = _preview.ContentBounds();
            View.Camera.Frame((min + max) * 0.5f, MathF.Max((max - min).Length(), 1));
        }
    }

    private static string TitleOf(Shell shell, AssetId asset) =>
        "Prefab: " + Path.GetFileName(shell.Database?.Find(asset)?.Path ?? "?");

    // The file's entities, with its own IDs, as a scene loads.
    private bool Load(Shell shell, string path)
    {
        if (shell.Project is not { } project)
        {
            return false;
        }
        try
        {
            Crucible.Scenes.Scene.Load(_preview.World, File.ReadAllBytes(project.FileOf(path)), prefabs: shell.Prefabs);
            Crucible.Assets.Api.StartLoads(_preview.World.Live);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                              System.Text.Json.JsonException or InvalidDataException)
        {
            shell.Log($"Can't open {path}: {exception.Message}");
            return false;
        }
    }
}

/// <summary>A prefab's document (ADR 0151): read-only while the game plays; saving writes its file.</summary>
internal sealed class PrefabDocument(Shell shell, AssetId prefab, string path, World world)
    : EditorDocument(System.IO.Path.GetFileName(path), world)
{
    /// <summary>The prefab's asset.</summary>
    public AssetId Prefab { get; } = prefab;

    /// <summary>Its path under Assets.</summary>
    public string Path { get; } = path;

    public override bool IsReadOnly => shell.IsPlaying;

    internal override string ReadOnlyReason => $"Stop playing to change {Title}";

    public override bool Save() => shell.SavePrefabDocument(this);
}

internal sealed partial class Shell
{
    private void RegisterPrefabWorkspace()
    {
        AddWorkspace(PrefabWorkspace.WorkspaceKey, "Prefab Editor", () => new PrefabWorkspace(this), null);
        AddAssetOpener(PrefabWorkspace.WorkspaceKey, "Prefab Editor", Prefab.Extension,
            asset => OpenWorkspace(PrefabWorkspace.WorkspaceKey, Entity.Null, asset.Id));
        Commands.Add(new Command("Hierarchy.OpenPrefab", "Open Prefab", () => OpenPrefabOf(Selection.Selected),
            () => HasSelection() && IsPrefabFileInstance(Selection.Selected)));
    }

    /// <summary>Whether an entity is an instance of a prefab file (not of a model, which has no tab).</summary>
    internal bool IsPrefabFileInstance(Entity entity) =>
        HasLive(entity) && World.Has(entity, Components.Of<PrefabInstance>()) &&
        Database?.Find(World.Read<PrefabInstance>(entity).Prefab)?.Path.EndsWith(Prefab.Extension, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Opens an instance's prefab in its tab (ADR 0150): the instance's own, nested or not.</summary>
    internal PrefabWorkspace? OpenPrefabOf(Entity instance)
    {
        if (!IsPrefabFileInstance(instance))
        {
            return null;
        }
        AssetId prefab = World.Read<PrefabInstance>(instance).Prefab;
        return OpenWorkspace(PrefabWorkspace.WorkspaceKey, Entity.Null, prefab) as PrefabWorkspace;
    }

    /// <summary>
    /// Writes a prefab's tab to its file (Ctrl+S): its one top-level entity
    /// and what's under it. The open scene was saved just before, so its
    /// instances load again from the new file with their own overrides.
    /// </summary>
    internal bool SavePrefabDocument(PrefabDocument document)
    {
        World world = document.World;
        IReadOnlyList<Entity> roots = RootOrder.RootsOf(world);
        if (roots.Count != 1)
        {
            Status($"{document.Title} needs one entity at the top: put the others under it");
            return false;
        }
        if (Project is null || !CanChange(document.Path))
        {
            return false;
        }
        byte[] bytes = Prefab.Save(world, roots[0], document.Prefab, Prefabs);
        // The scene as it is, against the prefab as it was: its overrides stay its own.
        byte[]? scene = _context.HasWorld ? Scene.Save(SceneWorld, SceneId, Prefabs) : null;
        if (!AssetFileEdit.Write(this, document.Path, bytes))
        {
            return false;
        }
        document.History.MarkSaved();
        if (scene is not null)
        {
            ReplaceScene(SceneWorld, scene);
        }
        Log($"Saved {document.Title}");
        return true;
    }
}
