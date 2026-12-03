# 0151 — Editor documents

**Status:** Accepted (2026-12-02); built with the Prefab tab (ADR 0150,
point 8). Tried by hand by the owner; names settled as drafted
(2026-12-03; docs/naming.md).

## Context

The editor edited one thing: the open scene. Its World, Selection, and
undo History were the shell's own, and every panel, tool, and command used
them. The Prefab tab (ADR 0150) needs a second thing to edit, a prefab in
a world of its own, with the Hierarchy, Inspector, handles, and Edit
commands working on it as on the scene. The owner asked for this to be
general, so any editor (an extension's character editor, the map editor)
could do the same.

## Options

- **What the panels act on with a Prefab tab in front:** they follow the
  tab (whichever of the Viewport or a document's tab was last clicked
  in); or the tab holds its own hierarchy and inspector.
- **The scene's instances after saving the prefab:** reloaded on save;
  updated live while editing.
- **While the game plays:** the tab read-only; editable with saving
  refused.
- **The tab's view:** the prefab alone; in the scene's context.

## Decision

Decided by the owner (2026-12-02): every first option, the panels'
following made general.

1. **`EditorDocument`** (public): a `World`, its `Selection`, its
   `History` (`UndoHistory`), a `Title`, `IsDirty`, `virtual IsReadOnly`,
   and `virtual Save()`. The open scene has one (internal); a workspace
   offers its own as `Workspace.Document`.
2. **The one in front.** The shell's `World`, `Selection`, and `History`
   are the document in front's (`Shell.Document`), so the Hierarchy, the
   Inspector, the viewport tools, the gizmos, and the Edit commands follow
   it with no change of their own. Extensions see the same through
   `editor.Selection`, `editor.Undo`, and `editor.Scene.World`, plus
   `editor.Document` and `editor.DocumentChanged`.
3. **What brings one to the front:** a press in a view (before its tool
   acts), its tab brought forward (its header clicked), focus moving into
   the Viewport or a workspace with a document, and opening such a
   workspace. The one asked for last stays asked for: read-only now, it
   comes to the front once it can. Its tab closing brings the scene's back.
4. **Each keeps its own** selection and undo history: switching doesn't
   lose either. Ctrl+S saves the document in front.
5. **Views show the document they belong to.** Only views of the
   document in front outline its selection and draw its handles and
   gizmos; a view of another is looked through until pressed.
6. **Read-only** (`IsReadOnly`, a prefab while the game plays): it can't
   come to the front, saying why in the status bar; Play brings the
   scene's forward, and Stop the one asked for back. Gating every edit instead would have meant a check in
   each command, tool, and panel.
7. **Closing a document's tab with unsaved changes asks** ("Save changes
   to House.crprefab before closing?": Save, Don't Save, Cancel), as
   quitting does for each, then for the scene. A workspace whose subject
   is gone closes without asking: there's nothing to save it to.
8. **The scene's own work stays the scene's:** saving it, opening and
   making scenes, recovery (ADR 0148), Play, standalone runs, and
   workspaces' entities use the scene's world whichever document is in
   front, and bring the scene's to the front first where they change it.

## How it works

- `Shell.SceneDocument`, `Document`, `SceneWorld`, `IsSceneDocument`,
  `ActivateDocument`, `DocumentChanged`, and a `SelectionChanged` that
  follows the document in front (the Hierarchy listens to it), in
  `Shell.Documents.cs`. Each document's history and selection are
  attached once: a change reaches the editor while it's in front, and
  marks its tab (`HasUnsavedChanges`) either way.
- `FollowDocument`, each frame, notes the document asked for: a tab
  whose header was clicked shows its panel without focusing anything in
  it, so a tab coming forward counts as well as focus moving.
- Saving a prefab (`Prefab.Save`) gives new scene IDs only to what it
  writes; it gave them to every entity in the world, so the tab's preview
  lights became top-level entities and every later save was refused.
- `SceneView.OnPointerDown` brings the view's document forward first;
  `DocumentOf(view)` is the scene's for a view of the scene's world, else
  the document of the workspace holding it whose world the view shows.
- An extension's code reloading drops its handlers and undo steps from
  every document, not only the one in front.

## Consequences

- Code that kept the shell's `Selection` object to listen to now listens
  to `SelectionChanged`; an extension listening to `editor.Selection`
  hears the scene's, and `DocumentChanged` says when to look again.
- The map editor (ADR 0135) keeps its own world as before; it could move
  onto a document later.
- Checked by `launcher.jit.prefab-tab` (`PrefabTabChecks`), with ADR 0150's
  tab.
