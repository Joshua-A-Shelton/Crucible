# 0150 — Prefab editing

**Status:** Accepted (2026-12-02); the review's findings, order 5:
prefab editing. Built in two parts: the scene's side (making, applying,
nesting, removing; 2026-12-02), then the Prefab tab (2026-12-02, with
ADR 0151's editor documents). Both tried by hand by the owner, their
names settled as drafted (the scene's side 2026-12-02, the Prefab tab's
2026-12-03; docs/naming.md).

## Context

Prefabs (ADR 0045) could be instanced and their instances' changes saved
as overrides, but nothing in the editor made a prefab, changed one, or
applied an instance's changes back to it (findings, Editor). An instance
couldn't remove its prefab's entities: saving refused. Only the outermost
instance was marked, so the editor couldn't tell which prefab an entity
inside a nested one came from.

## Options

- **Making:** a menu command or a row dragged into Assets, the entity
  then an instance; or a file written only, the entity left plain.
- **Where the menu's prefab goes** (asked after trying the first build,
  where it went to the folder Assets showed): a save dialog; a fixed
  Assets/Prefabs; beside the scene.
- **A drop on the Assets panel's tiles** (rows, and files from other
  programs): into the folder shown, labelled while over it; only folder
  tiles, the tree, and the breadcrumb taking drops; asking where.
- **Applying:** per field, per component, or all; or all only.
- **Editing a prefab on its own:** a tab of its own; or in place in the
  scene.
- **Nesting:** every level an instance, Apply offering each; or the
  outermost only.
- **Removing a prefab's entities in an instance:** built now, with
  Restore in the menu; or still refused.

## Decision

Decided by the owner (2026-12-02): every first option; for a drop on the
tiles, the folder shown, labelled.

1. **Create Prefab…** (`Hierarchy.CreatePrefab`, a row's menu) asks
   where, never writing to the folder the Assets panel happens to show:
   the platform's save dialog for one entity ("Crucible prefabs", named
   after it), its folder dialog for several (each named after itself,
   `House 2.crprefab` if taken). It starts in the folder the last prefab
   was made in this session (`Shell.PrefabFolder`), else Assets/Prefabs if
   there is one, else Assets. Outside the project's Assets, or over a file,
   it's refused. Rows can also be dragged into the Assets panel: onto a
   folder tile, into it; onto the tiles, into the folder shown, which a
   label over them names while they're there ("Add to Assets/Models"), as
   for files from other programs (ADR 0115's amendment). Each entity, with
   what's under it, becomes the prefab and an instance of it. Its
   descendants take the IDs an instance gives its prefab's entities, so
   references to them, which go by entity, hold. Instances under it become
   nested in it. An instance's root, or part of one, isn't made a prefab:
   unpack it first.
2. **Unpack Prefab** (`Hierarchy.UnpackPrefab`): one level. The
   instance's root becomes plain and the instances it held become
   outermost, their entities taking the IDs they'd have as such.
3. **Nested instances are marked** (`PrefabInstance.Outer`): every
   instance in a prefab gets `PrefabInstance`, with the root of the
   instance holding it; the outermost has none. Only outermost instances
   are saved as instances; the rest are their prefab's business.
4. **Apply:** a field's menu has Apply to Prefab beside Revert; a
   component's has Apply All beside Revert All; an outermost instance's
   row has Apply All Overrides (`Hierarchy.ApplyOverrides`). When an
   entity is inside nested instances, Apply has a submenu of each prefab
   whose value differs, outermost first ("Apply to Street", "Apply to
   Cottage"). Applying to a prefab writes the value there and the same
   value into each prefab holding it, so none of them overrides it; then
   the scene loads again, so every instance shows it. A model's prefab
   (its import) and a compiled plugin's can't take it and aren't offered.
   Apply All Overrides writes the instance as the prefab: its changed
   values, removed components and entities, and added entities, which
   take the IDs the prefab gives them (what referred to them is changed
   to match).
5. **Revert goes back one level:** to the outermost instance's prefab's
   value, as before. A field's name tells where its value comes from as
   a tooltip: "Overridden in Village" (the scene), "From Cottage" (a
   prefab overriding one inside it).
6. **Removing:** Delete inside an instance removes the entity, with
   what's under it. The instance saves the prefab's entities it removed
   as a list of their IDs (`"Removed": [ids]`, the topmost only). A
   removal of what the prefab no longer has is dropped; so is an override
   of it, and what was added under it goes under the instance's root.
   An outermost instance's menu has Restore Removed (n)
   (`Hierarchy.RestoreRemoved`). Moving a prefab's own entities inside an
   instance stays refused.
7. **Undo:** a change to prefab files (Create, Apply) or to an instance's
   shape (Unpack, Delete inside, Restore) is one step holding the files
   and the scene as saved before and after; undoing writes the files back
   and loads the scene again. Loading by scene ID keeps every reference,
   which a step that re-created only the instance's entities wouldn't.
8. **The Prefab tab (the second part, built 2026-12-02):** Open Prefab
   (`Hierarchy.OpenPrefab`, on an instance of a prefab file, nested or
   not) or a `.crprefab` opened from Assets ("Prefab Editor", ADR 0120)
   opens it in a tab of its own (`PrefabWorkspace`, "Prefab:
   House.crprefab"), one per prefab. It shows the prefab alone at the
   origin, framed, in a world of its own lit as previews are. It's a
   document (ADR 0151): the panels and Edit commands follow it while it's
   in front, with its own selection and undo; Ctrl+S writes the file
   (refused unless it has one entity at the top), and the open scene,
   saved just before against the old prefab, loads again so its
   instances follow with their own overrides kept; the scene's history
   and saved state don't change. Its tab is marked while unsaved and asks
   on close; while the game plays it can't come to the front ("Stop
   playing to change House.crprefab"). The scene's prefab commands
   (Create, Apply, Unpack, Restore Removed) stay the scene's: in the tab,
   a nested prefab's entities change in its own tab ("Open House to
   change what's in it"), a model's not at all ("House is a model: what's
   in it can't be changed here").

## Consequences

- `SceneLoader.Load` marks every instance (the `outermost` flag is gone);
  a prefab whose root is itself an instance keeps only the outer mark.
- Loading tolerates a prefab that lost entities an instance names: such
  overrides and removals are dropped, added entities go under the root.
- Copying an entity inside an instance copies it plain.
- Applying reloads the scene: cheap for the editor's scenes, and the only
  way every other instance of the prefab shows the change.
- The checks: `PrefabRemovalTests` (removals saved and loaded, with what's
  under them, dropped when the prefab changes; nested marks);
  `PrefabTests` updated (nested instances marked; removing no longer
  refused); `launcher.jit.prefab-editing` (`PrefabEditingChecks`): Create
  Prefab's dialog answered (refused outside Assets and over a file, the
  extension added, the folder remembered) and its undo, Apply to Prefab reaching another instance, a
  submenu of levels for nested prefabs and Apply to each, the tooltips,
  Delete inside an instance and Restore Removed, Apply All Overrides with
  an added entity, Unpack Prefab, a row dragged into Assets with the label naming where, and the scene
  saving as it loads.
