# 4. Scenes, prefabs, and saves

A **scene** is a file of entities. A **prefab** is a scene with one root
that other scenes place copies of. A **save game** is the player's
progress on top of the scenes as they ship. All three are made of the
same thing, components written as JSON, so this chapter starts with how
a component becomes JSON and works up.

## 4.1 How data is saved: `[Serialized]`

`[Serialized]` on a `partial` type makes Crucible's serializer generator
write a reader and writer for it at compile time:

- its **public fields and public get/set properties** are saved, in the
  order they're declared;
- `[Serialized]` on a non-public member saves that one too;
  `[NotSerialized]` leaves a public one out;
- it needs a parameterless constructor, which is where reading starts:
  fields missing from the file keep the constructor's values;
- anything the generator can't save is a **compile error** naming the
  member, never a runtime surprise.

Supported member types: numbers, `bool`, `string`, `Guid`, enums,
`System.Numerics` vectors, quaternions and matrices, `Entity`,
`AssetId`, nullable values, arrays, `List<T>`, `Dictionary<string, T>`,
fixed-size inline arrays (for C++ arrays), and other `[Serialized]`
types, nested.

Why generated code instead of reflection: reflection-based serializers
break under NativeAOT trimming (chapter 1, §1.5), and generated code is
faster. The generator also produces the metadata the Inspector uses
(chapter 2, §2.4), so what's saved and what's shown always agree.

### Changing a type later

Data outlives code. Three tools keep old files readable as types change:

**Renaming** a type, field, or C# enum value: mark the new name with the
old one.

```csharp
[Component, Serialized, FormerlyNamed("MyGame.Hitpoints")]
public partial struct Health
{
    [FormerlyNamed("Hp")]
    public float Current;
}
```

**Reshaping** a type: give it a version and a migration. The version is
written into the data as `"$version"`; reading data with a lower version
calls `Migrate` on the raw JSON first.

```csharp
[Serialized(Version = 2)]
public partial struct Health
{
    public float Current;
    public float Max;

    // Version 1 stored a percentage.
    static void Migrate(JsonObject data, int fromVersion)
    {
        if (fromVersion < 2 && data["Percent"] is { } percent)
        {
            data["Current"] = percent.GetValue<float>();
            data["Max"] = 100f;
            data.Remove("Percent");
        }
    }
}
```

**Moving data between components** (splitting one into two, say):
register an upgrade, which sees each old component as JSON as scenes
and prefabs are read and may move values into other components:

```csharp
Scene.AddComponentUpgrade("MyGame.Mover", (component, companions) =>
{
    if (component["Speed"] is not { } speed) return false;
    companions["MyGame.Locomotion"] = new JsonObject { ["MaxSpeed"] = speed.DeepClone() };
    component.Remove("Speed");
    return true;
});
```

The companions are added to the entity unless it already has them. An
old component that nothing registers any more, once emptied, is dropped
and replaced by its companions. These tools cost nothing until an old
file is read.

## 4.2 Scene files

A scene is a `.crscene` file, JSON, readable and diffable:

```json
{
  "$guid": "6ea19c76-2e22-4a7a-be4d-df460ee6ee56",
  "Entities": [
    {
      "Id": "0729172eb83122bf",
      "Components": {
        "Crucible.Scenes.EntityName": { "Value": "Lamp Light" },
        "Crucible.Render.PointLight": { "Color": [1, 0.78, 0.5], "Intensity": 7, "Range": 7 },
        "Crucible.Scenes.LocalTransform": {
          "Position": [3.95, 2.75, -2.5], "Rotation": [0, 0, 0, 1], "Scale": [1, 1, 1]
        }
      },
      "Children": [ … ]
    }
  ]
}
```

- **`$guid`** is the scene's asset ID (chapter 5).
- **Each entity has a random 64-bit scene ID** (`"Id"`), kept across
  saves in a small component (`SceneEntityId`). The world's `Entity`
  values change every time a scene is loaded; scene IDs don't. They're
  what references, prefab overrides, and undo use. They're random rather
  than counted so that two people adding entities on different branches
  of version control can't make the same ID.
- **Components are keyed by their registered name**, the type's full
  name (`Crucible.Render.PointLight`). A component that nothing
  registers when the file is read is kept by the editor and skipped by a
  game (chapter 2, §2.11).
- **Children are nested** inside their parent, in order, so the file
  reads like the editor's Hierarchy.
- An `Entity` field is written as the target's scene ID, and read back
  as whatever entity that becomes, so references survive loading.

Only `[Serialized]` components are written. Components that are caches
or per-frame state (a `WorldTransform`, physics' internal handles)
aren't, and are rebuilt when the scene runs.

### Loading and saving from code

```csharp
// While frames go on: the entities appear together, in one frame,
// once everything they need (meshes, textures) has loaded.
SceneLoadRequest request = Scene.LoadAsync(context.World, dungeonId);

// At once, from bytes (tools, tests):
SceneLoad loaded = Scene.Load(world, bytes);       // loaded.Roots, loaded.SkippedComponents
byte[] json = Scene.Save(world, sceneId, prefabs);
```

`LoadAsync` is the normal way for a game to open another scene. It needs
`SceneLoadSystem` in the schedule, which the default frame has. Loading
adds entities beside whatever the world has; to replace a level, destroy
the old level's entities first. `Scene.Load` with `newIds: true` gives
the loaded entities fresh scene IDs, for loading the same scene twice.

## 4.3 Prefabs

A prefab (`.crprefab`) is a scene file with exactly one root entity.
Placing it in a scene makes an **instance**: a copy that keeps following
the prefab. Change the prefab and every instance changes, except where an
instance overrides a value.

### How an instance is stored

An instance isn't stored as a copy. It's stored as the prefab's ID plus
what differs:

```json
{
  "Id": "18cc09c477a8d09b",
  "Prefab": "8d1c2b3a-4e5f-4a6b-9c7d-0e1f2a3b4c03",
  "Overrides": {
    "18cc09c477a8d09b": {
      "Components": { "Crucible.Scenes.LocalTransform": { "Position": [-3, 0, 10] } },
      "Removed": [ "MyGame.Loot" ]
    }
  },
  "AddedChildren": { "18cc09c477a8d09b": [ { "Id": "…", "Components": { … } } ] },
  "Removed": [ "…" ]
}
```

- **Overrides hold only the fields that changed.** Saving compares each
  component's JSON with the prefab's field by field (nested objects
  recursively, arrays and plain values whole) and writes the difference.
  Above, only `Position` is overridden; the instance's rotation and scale
  still come from the prefab, so changing them in the prefab reaches it.
- **Loading** creates the prefab's entities, merges each override's JSON
  into the prefab's value, and reads the result. Because the merge
  happens on JSON, the generated readers need nothing special for
  prefabs.
- **Entities inside an instance get derived IDs.** The instance's root
  has the instance's own ID; every other entity's ID is computed from the
  instance's ID and that entity's ID inside the prefab (a SplitMix64-style
  mix, `Prefab.Derive(instance, inner)`). So the same prefab entity has
  a different, but stable, ID in each instance, and overrides and
  references can name it without anything stored.
- Components the prefab entity doesn't have are added in full;
  `"Removed"` lists components (per entity) and the prefab's entities
  (per instance) that the instance removed; `"AddedChildren"` are
  entities the instance added under one of its entities.

**Nesting.** A prefab can contain instances of other prefabs. A file only
overrides the instances it contains directly, wherever in them the change
is: a village scene's change to a door inside a house prefab is part of
the village's override of the house. Nothing stacks several layers of
overrides. A prefab whose root is itself an instance is a **variant** of
that prefab.

**Imported models are prefabs.** A model file (chapter 5) instantiates
directly: a root entity, then one entity per node in the model, each
with an ID made from a hash of its name path (`Body/Lid`), so
re-exporting the model with nodes in another order keeps overrides in
place. Reimporting a model updates every instance of it.

What can't be expressed is refused when saving: moving an entity that
came from the prefab to another parent inside the instance, for example.

### In the editor

- **Create Prefab…** (on a Hierarchy row's menu, or dragging rows into
  the Assets panel) turns entities into prefabs and their originals into
  instances. References to their descendants keep working because the
  descendants take the IDs an instance gives its prefab's entities.
- **Unpack Prefab** makes an instance plain entities, one level at a
  time.
- **Apply to Prefab** and **Revert** on a field's menu; **Apply All** and
  **Revert All** on a component's; **Apply All Overrides** on an
  instance's row. Inside nested instances, Apply offers each prefab whose
  value differs, outermost first.
- A field's tooltip tells where its value comes from: "Overridden in
  Village", "From Cottage".
- Deleting an entity inside an instance records it in the instance's
  `"Removed"`; **Restore Removed** brings them back.

From code:

```csharp
PrefabLibrary prefabs = Prefab.FromAssetSource();
Entity goblin = Prefab.Instantiate(context.World, goblinPrefabId, prefabs, parent: camp);
```

`Instantiate` makes an instance with a new random ID. `Prefab.Save`
writes an entity and its descendants as a prefab.

## 4.4 Save games

A save game keeps the player's progress, and only that:

- the game's `[Serialized]` **services** (chapter 3, §3.6): quest logs,
  inventories, flags;
- every entity marked with the **`Saved`** tag: its components in full;
  for an entity from a scene, that it was destroyed, if it was;
- entities made while playing, if they're marked `Saved`;
- which scenes are open.

Loading opens those scenes **as they now ship**, then puts the saved
state over them. Everything not marked comes from the scene files. So a
game update that fixes a scene reaches saves made before the update, and
saves stay small.

`Saved` is a component you add in the editor to the entities whose state
matters (a chest that's been opened, a door unlocked) or in code to
entities made at run time. It is different from `[Serialized]`:
`[Serialized]` means "this component type can be written to files", for
scenes as well as saves; `Saved` means "this entity's state belongs in
the save game".

```csharp
SaveTask saving = SaveGames.Save("Slot 1", summary: "Mountain Pass, level 12");
…
if (saving.IsDone && !saving.Succeeded) Log.Error(saving.Error);

SaveTask loading = SaveGames.Load("Slot 1");
IReadOnlyList<SaveInfo> slots = SaveGames.List();   // headers only, for a load menu
```

How it works:

- **The file** (`<slot>.crsave`) is a small binary container with two
  parts: a header and the save, each JSON compressed with zstd. The header
  holds the file format's version and encoding, the game's save version,
  when it was saved, play time (`SaveGames.PlaySeconds`), and the
  summary. A load menu reads only headers.
- **Slots** are named with letters, digits, `-`, `_`, and spaces.
- **Writing is safe:** the state is captured on the main thread, then
  compressed and written on a background job to `<slot>.crsave.tmp`, which
  is swapped in with the previous save kept as `<slot>.crsave.bak`. A
  crash while saving never leaves a broken save.
- **Where:** a packaged game writes to the player's data folder,
  `<Game>/Saves`. Run from its project or the editor, it uses the
  project's `Cache/Saves`, so saves made while developing never mix with
  a player's.
- **Loading** reads and migrates the file on a job; then the world's scene
  entities are removed, the saved scenes load, and once they're in, the
  saved state is applied. `SaveGamesSystem`, in `BeginFrame`, moves this
  along and counts play time.
- **Versions:** each type migrates itself (§4.1). A game can also set
  `SaveGames.Migration` to a `SaveMigration` that runs first, on the whole
  save, for changes across types. A save from a newer version of the game
  is refused. Services and components the game no longer has are kept in
  the save as JSON and written back, so going back to an older version
  of a game loses nothing.

## 4.5 In the editor

- **Making a scene:** File > New Scene clears the editor for a scene not
  yet saved, which Save names. Or right-click a folder in the Assets panel
  (or the empty space beside its files) and choose Create > Scene: that
  writes an empty `New Scene.crscene` into the folder (numbered if the
  name's taken) as one undo step, with its name ready to type. It doesn't
  open it, so the scene you're editing stays; double-click to open it.
- **Finding an entity:** type in the search field above the Hierarchy. It
  shows the entities whose name has the text in it, or that have a
  component whose name does, so "light" finds the sun whatever it's
  called, and "transform" everything that has one. They stay under their parents, which are greyed when they don't
  match themselves. Enter goes to the first match, and Edit > Select All
  selects all of them. Escape clears the search, with the tree folded as it
  was and what you selected in view.
- Every edit is an undo step, recorded as JSON before and after, so undo
  works the same for every component.
- **Autosave and recovery:** the editor keeps recovery copies of unsaved
  scenes in `Cache/Recovery`, and offers them after a crash.
- **Play** snapshots the scene, runs it, and restores the snapshot when
  Play stops, so nothing done while playing changes the scene.
- The editor reopens the last scene of each project.
