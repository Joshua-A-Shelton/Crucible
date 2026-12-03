using Crucible.Assets;
using Crucible.Ecs;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// Documents (ADR 0151): the open scene's and workspaces' own (a prefab's
/// tab). The one in front is the editor's <see cref="Document"/>: the
/// shell's World, Selection, and History are its, so the Hierarchy, the
/// Inspector, the viewport tools, and the Edit commands follow it. The tab
/// last clicked in decides: a view's press, or focus moving into the
/// Viewport or a workspace with a document.
/// </summary>
internal sealed partial class Shell
{
    private EditorDocument? _document;
    private EditorDocument? _sceneDocument;
    private readonly HashSet<EditorDocument> _attached = [];
    private Dialog? _closeConfirm;

    /// <summary>The open scene's document.</summary>
    internal EditorDocument SceneDocument => _sceneDocument ??= Attach(new EditorDocument(this));

    /// <summary>The document the editor acts on now: the scene's, or a workspace's (ADR 0151).</summary>
    internal EditorDocument Document => _document ?? SceneDocument;

    /// <summary>Whether the editor acts on the open scene now (not a prefab's tab).</summary>
    internal bool IsSceneDocument => Document.IsScene;

    /// <summary>The open scene's world, whichever document is in front.</summary>
    internal World SceneWorld => _context.World;

    /// <summary>Another document came to the front (or went back to the scene's).</summary>
    internal event Action? DocumentChanged;

    /// <summary>The selection of the document in front changed, or another document came to the front.</summary>
    internal event Action<Selection>? SelectionChanged;

    /// <summary>
    /// Makes a document the editor's; false (saying why) if it's read-only
    /// now. Gone entities leave its selection.
    /// </summary>
    internal bool ActivateDocument(EditorDocument document)
    {
        if (document == Document)
        {
            return true;
        }
        if (document.IsReadOnly)
        {
            Status(document.ReadOnlyReason);
            return false;
        }
        Attach(document);
        _document = document.IsScene ? null : document;
        World world = document.World;
        if (document.Selection.All.Any(entity => !world.IsAlive(entity)))
        {
            document.Selection.Set([.. document.Selection.All.Where(world.IsAlive)]);
        }
        DocumentChanged?.Invoke();
        SelectionChanged?.Invoke(document.Selection);
        SceneChanged?.Invoke();
        UpdateTitle();
        return true;
    }

    // A document's history and selection reach the editor while it's in front.
    private EditorDocument Attach(EditorDocument document)
    {
        if (!_attached.Add(document))
        {
            return document;
        }
        document.History.Changed += _ =>
        {
            if (document == Document)
            {
                SceneEdited();
            }
            else if (FindDocumentTab(document) is { } tab)
            {
                ShowDocumentTitle(tab, document);
            }
        };
        document.Selection.Changed += selection =>
        {
            if (document != Document)
            {
                return;
            }
            if (!selection.Selected.IsNull)
            {
                _inspectedAsset = AssetId.None; // an entity picked: the inspector shows it instead
            }
            SelectionChanged?.Invoke(selection);
        };
        return document;
    }

    /// <summary>The document a view shows: the scene's for the Viewport's, its workspace's for one showing that world.</summary>
    internal EditorDocument? DocumentOf(SceneView view)
    {
        if (view.World is null)
        {
            return SceneDocument;
        }
        for (UIElement? at = view.Parent; at is not null; at = at.Parent)
        {
            if (at is Workspace { Document: { } document } && document.World == view.World)
            {
                return document;
            }
        }
        return null;
    }

    /// <summary>Whether a view shows the document in front: its selection outlined, its handles and gizmos drawn.</summary>
    internal bool ShowsDocument(SceneView view) => DocumentOf(view) == Document;

    /// <summary>A press in a view makes its document the editor's.</summary>
    internal void ActivateDocumentFor(SceneView view)
    {
        if (DocumentOf(view) is { } document)
        {
            ActivateDocument(document);
        }
    }

    // Each frame: focus in the Viewport or a workspace with a document makes
    // that one the editor's; a document whose tab closed gives way to the scene's.
    private void FollowDocument()
    {
        if (_document is { } open && FindDocumentTab(open) is null)
        {
            ActivateDocument(SceneDocument);
        }
        for (UIElement? at = Main.Root.FocusedElement; at is not null; at = at.Parent)
        {
            if (at is ViewportPanel)
            {
                ActivateDocument(SceneDocument);
                return;
            }
            if (at is Workspace { Document: { } document })
            {
                if (document != Document && !document.IsReadOnly)
                {
                    ActivateDocument(document);
                }
                return;
            }
        }
    }

    // The scene's comes back to the front: a scene opened or made, the game played.
    private void ActivateSceneDocument()
    {
        if (!IsSceneDocument)
        {
            _document = null;
            DocumentChanged?.Invoke();
            SelectionChanged?.Invoke(Selection);
            SceneChanged?.Invoke();
            UpdateTitle();
        }
    }

    private Workspace? FindDocumentTab(EditorDocument document) =>
        Workspaces.FirstOrDefault(workspace => workspace.Document == document);

    // A document's tab marks it while it has unsaved changes.
    internal static void ShowDocumentTitle(Workspace workspace, EditorDocument document) =>
        workspace.ShowUnsaved(document.IsDirty);

    /// <summary>Saves the document in front (Ctrl+S): the scene, or a workspace's.</summary>
    internal bool SaveDocument()
    {
        if (IsSceneDocument)
        {
            return SaveScene();
        }
        EditorDocument document = Document;
        bool saved = document.Save();
        if (saved && FindDocumentTab(document) is { } tab)
        {
            ShowDocumentTitle(tab, document);
        }
        UpdateTitle();
        return saved;
    }

    /// <summary>
    /// A workspace's tab closing (its ×, Done, Close): one holding unsaved
    /// changes asks first, Save, Don't Save, or Cancel. True if it closes now.
    /// </summary>
    internal bool ConfirmClose(Workspace workspace, Action close)
    {
        if (workspace.Document is not { IsDirty: true } document)
        {
            close();
            return true;
        }
        if (_closeConfirm?.IsOpen == true)
        {
            return false;
        }
        _closeConfirm = new Dialog($"Save changes to {document.Title} before closing?", "Save", "Don't Save", "Cancel");
        _closeConfirm.Chosen += (_, choice) =>
        {
            _closeConfirm = null;
            if (choice == 0 ? document.Save() : choice == 1)
            {
                close();
            }
        };
        _closeConfirm.Open(Main.Root);
        return false;
    }

    /// <summary>The closing dialog while it's open, for the checks.</summary>
    internal Dialog? CloseDialog => _closeConfirm?.IsOpen == true ? _closeConfirm : null;

    // Quitting: each workspace document with unsaved changes asks in turn, then the scene.
    private void ConfirmDocuments(Action then)
    {
        if (Workspaces.FirstOrDefault(workspace => workspace.Document is { IsDirty: true }) is { } dirty)
        {
            ConfirmClose(dirty, () =>
            {
                ClosePanelNow(dirty);
                ConfirmDocuments(then);
            });
            return;
        }
        then();
    }
}
