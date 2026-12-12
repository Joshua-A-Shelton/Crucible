# Scenes

A learning note for M4 step 4 (ADR 0041): how a world becomes a scene file
and back, and why the file looks the way it does.

## What gets saved

Mark a component type for saving with both attributes:

```csharp
[Component, Serialized]
public partial struct Health
{
    public int Value;
}

[Component]                 // registered, but never saved: a runtime cache
public struct PathCache { ... }
```

`[Component]` registers the type (the generator writes the call);
`[Serialized]` gives it a JSON reader and writer. Both together put it in
scenes. Anything recomputed at runtime should stay unsaved.

## The file

```json
{
  "$guid": "5e1f0c2a-9b3d-4e6f-8a7b-0c1d2e3f4a5b",
  "Entities": [
    {
      "Id": "720e61166ec44974",
      "Components": {
        "Game.Health": { "Value": 10 }
      },
      "Children": [
        {
          "Id": "1a0ba0d4c9bea5fe",
          "Components": {
            "Game.Follow": { "Target": "720e61166ec44974", "Distance": 1.5 }
          }
        }
      ]
    }
  ]
}
```

- **`$guid`** is the scene's own asset ID. Crucible's own files carry it
  inside, so they need no sidecar.
- **`Id`** is the entity's scene ID: random, 64 bits, and kept across
  saves (in a `SceneEntityId` component). Random rather than numbered so
  that adding an entity doesn't renumber the rest of the file, and so two
  people adding entities on different branches don't pick the same one.
- **Components** are keyed by type name, in name order, so the file only
  changes where the scene did.
- **Children** are nested inside their parent, in order, like the editor's
  scene tree.

## Entity references

A component can point at another entity:

```csharp
[Component, Serialized]
public partial struct Follow { public Entity Target; public float Distance; }
```

An `Entity` value is an index and a generation, which mean nothing in
another session. So while a scene is saved, the generated serializer writes
the target's *scene ID* instead; while it loads, it maps that ID to the
newly created entity. A reference to an entity outside the scene (or
destroyed) is written as null.

Loading reads the file twice. The first pass creates every entity and the
hierarchy; the second reads components. By then every scene ID has an
entity, so a reference can point anywhere in the file, even at an entity
that appears later.

## Loading adds, it doesn't replace

`Scene.Load` creates the scene's entities beside whatever the world holds.
Load the same file twice with `newIds: true` and you get two independent
copies, each with its own scene IDs and with references kept inside each
copy. Prefabs (step 8) build on this.

## Round trips

The milestone's test is that saving, loading, and saving again gives the
same bytes. That checks everything at once: every value survives, IDs are
kept, order is stable, and nothing drifts.

## When a saved component changes

A scene stores each component under its type's full name, with its fields
by name. Change either and files saved before stop matching. A game in
production may have hundreds of levels, so Crucible gives two ways to keep
them reading (ADR 0164):

- **Renamed: `[FormerlyNamed]`.** Put the old full name on the type
  (`[FormerlyNamed("MyGame.Health")]`), or the old field name on a field.
  Old files read as the new type, and the next save writes the new name.
  This is all a rename needs.
- **Reshaped: `Scene.AddComponentUpgrade`.** When fields move, merge, or
  change meaning, register an upgrade for the component's saved name, from
  your plugin's or game's start. It gets the component's JSON as saved and
  rewrites it in place, and can add companions (other components the old
  one's fields now live in). It returns false for a component that's
  already current, so it costs a dictionary lookup per component and
  nothing more. Overrides on prefab instances are upgraded too.

Keep an upgrade as long as files from before it may still be opened. The
engine's own changes don't use these: it rewrites its samples once
instead (ADR 0162), since test scenes shouldn't keep code alive.
