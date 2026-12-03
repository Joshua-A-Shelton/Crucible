using Crucible.Ecs;

namespace Crucible.Editor;

/// <summary>
/// Something the editor edits (ADR 0151): a world, what's selected in it,
/// and its undo history. The open scene is one; a workspace may hold
/// another (<see cref="Workspace.Document"/>: a prefab in its tab). The tab
/// last clicked in, the Viewport or such a workspace, makes its document
/// the editor's: the Hierarchy, the Inspector, the viewport tools, and the
/// Edit commands then act on it.
/// </summary>
public class EditorDocument
{
    private readonly World? _world;
    private readonly Shell? _scene;
    private string _title;

    /// <summary>A document of a world its owner keeps alive while the document is used.</summary>
    public EditorDocument(string title, World world)
    {
        ArgumentNullException.ThrowIfNull(world);
        _title = title;
        _world = world;
    }

    // The open scene's: its world is the frame loop's, there from the editor's start.
    internal EditorDocument(Shell shell)
    {
        _scene = shell;
        _title = "";
    }

    /// <summary>Its name, as the Hierarchy's tab shows it ("House.crprefab").</summary>
    public string Title
    {
        get => _scene?.SceneName ?? _title;
        set => _title = value;
    }

    /// <summary>The world edited.</summary>
    public World World => _world ?? _scene!.SceneWorld;

    /// <summary>What's selected in it.</summary>
    public Selection Selection { get; } = new();

    /// <summary>Its undo and redo; it knows whether there are unsaved changes.</summary>
    public UndoHistory History { get; } = new();

    /// <summary>Whether it has changes not saved.</summary>
    public bool IsDirty => History.IsDirty;

    /// <summary>
    /// Whether it can't be changed now (a prefab while the game plays): it
    /// doesn't become the editor's document until it can.
    /// </summary>
    public virtual bool IsReadOnly => false;

    /// <summary>Saves it (Ctrl+S while it's the editor's document); true if it was saved. Marks the history saved.</summary>
    public virtual bool Save() => _scene?.SaveScene() ?? false;

    // Why it can't be the editor's document now, for the status bar.
    internal virtual string ReadOnlyReason => $"{Title} can't be changed now";

    internal bool IsScene => _scene is not null;
}
