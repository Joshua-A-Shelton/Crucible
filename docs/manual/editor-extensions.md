# 8. Editor extensions

The editor can be extended from C#: new panels, menus and shortcuts,
custom Inspector cards and fields, viewport tools and gizmos, workspace
tabs, asset editors, importers, and previews. The editor's own optional
tools (map mode, the Sprite Sheet Editor, collider editing) are built
this way, on the same public API, in the official plugins. This chapter
covers every extension point, each with a complete example.

## 8.1 How extensions work

Editor code lives in an editor assembly: a project's or a plugin's
`Editor` folders (chapter 6, §6.5; chapter 7, §7.2). In it, every
non-abstract class deriving from `EditorExtension` with a public
parameterless constructor is made and started each time the project's
code loads, in order of their full type names:

```csharp
using Crucible.Editor;

namespace MyGame.Editor;

public sealed class MyGameExtension : EditorExtension
{
    public override void Start(EditorContext editor)
    {
        // Register panels, commands, tools, drawers… through `editor`.
    }

    public override void Stop()
    {
        // Optional: only for what the extension started on its own.
    }
}
```

Three rules make extensions safe to reload:

- **Everything goes through the `EditorContext`**, one per extension. It
  remembers what the extension added: panels, commands, tools, drawers,
  menu items, event handlers, textures. Before the code unloads (a hot
  reload, or closing the project), all of it is taken out again
  automatically. An extension never unregisters anything itself, and a
  reload can't leave a stale menu item behind.
- **Extension code can't crash the editor.** Every callback the editor
  makes into an extension (a command, a drawer, a tool's pointer event, a
  gizmo) is guarded: an exception is caught and logged as "*Extension*:
  *what* failed: *message*", and the editor carries on.
- **The editor's insides stay internal.** The context exposes a stable
  surface (`editor.Panels`, `.Workspaces`, `.Tools`, `.Commands`,
  `.Scene`, `.Assets`, `.Inspector`, `.Selection`, `.Undo`, and a few
  helpers), so the editor can change underneath without breaking
  extensions. The API may still change before Crucible 1.0.

What the context gives:

| Member | For |
|---|---|
| `Panels` | Dockable panels (§8.2) |
| `Commands` | Menu items and shortcuts (§8.3) |
| `Scene` | The open scene: changing components as undo steps, creating and deleting entities, gizmos, overlays, the Hierarchy's Create menu, the editor's own changes as events (§8.4) |
| `Selection` | The selected entities, and their changes |
| `Undo` | The undo history: your own steps and groups (§8.5) |
| `Inspector` | Custom cards and fields, required-component setup, warnings (§8.6) |
| `Tools` | Viewport tools (§8.7) |
| `Workspaces` | Workspace tabs (§8.9) |
| `Assets` | The project's assets: reading, writing, importing, menus, openers, previews (§8.10) |
| `Document`, `DocumentChanged` | The document in front (the scene, or a prefab in its own tab) |
| `SettingsChanged` | Something in Project Settings changed, by hand, undo, or redo (§7.5) |
| `Theme` | The editor's colours, by name |
| `Log`, `LogWarning`, `LogError`, `Status` | The Log panel and the status bar |
| `Ask(message, choices, answered)` | A question with buttons |
| `ChooseFile(kind, extensions, chosen)` | The platform's file dialog |

Editor UI is built from Crucible's own UI system (the same one games
use): `StackPanel`, `Grid`, `DockPanel`, `ScrollView`, `Label`, `Button`,
`Toggle`, `Slider`, `NumberField`, `TextField`, `ComboBox`, `ListBox`,
`TreeView`, `ColorField`, `Image`, `Canvas`, and so on, styled by the
editor's theme through style classes. `EditorIcons.Icon(name)`,
`EditorIcons.Button(name, toolTip)`, and `EditorIcons.Toggle(name,
toolTip)` make icon controls from Lucide icon names.

## 8.2 Panels

A panel is a dockable window: listed in the Window menu, docked,
floated, and saved in the layout like the editor's own. Each project has
its own layout, kept in the user's settings (never in the project), so
a plugin's panels open only in projects that use it. A panel the layout
names but nothing provides now (its plugin turned off, or its code
failing to build) isn't left as an empty tab: the layout remembers it,
with its state and the panel it sat beside, and it comes back there
when something provides it again.

```csharp
using Crucible.Ecs;
using Crucible.Editor;
using Crucible.UI;

namespace MyGame.Editor;

/// <summary>Counts the entities in the open scene, and those selected.</summary>
public sealed class SceneStatsPanel : EditorPanel
{
    public const string PanelId = "MyGame.SceneStats";

    private readonly EditorContext _editor;
    private readonly Label _entities = new();
    private readonly Label _selected = new();
    private readonly Toggle _live = new() { Text = "Update live", IsOn = true };

    public SceneStatsPanel(EditorContext editor) : base(PanelId, "Scene Stats")
    {
        _editor = editor;
        StackPanel body = new() { Spacing = 4, Margin = new Thickness(8) };
        body.Add(_entities);
        body.Add(_selected);
        body.Add(_live);
        AddChild(body);
    }

    // Every open panel's Tick runs once a frame.
    public override void Tick()
    {
        if (!_live.IsOn || _editor.Scene.World is not { } world)
        {
            return;
        }
        _entities.Text = $"{world.EntityCount} entities";
        _selected.Text = $"{_editor.Selection.Count} selected";
    }

    // Kept in the layout, so it comes back as it was.
    public override void SaveState(PanelState state) => state.Set("live", _live.IsOn);

    public override void LoadState(PanelState state) => _live.IsOn = state.GetBool("live", true);
}

public sealed class SceneStatsExtension : EditorExtension
{
    public override void Start(EditorContext editor) =>
        editor.Panels.Add(SceneStatsPanel.PanelId, "Scene Stats", () => new SceneStatsPanel(editor));
}
```

- `Panels.Add(id, title, create)` registers it; it appears in the Window
  menu, and `create` makes it when it's opened. The ID must be unique;
  prefix it with your game's or plugin's name. A taken ID returns false
  with a warning.
- `Panels.Open(id)` and `Panels.Close(id)` open (or bring forward) and
  close it from code.
- `EditorPanel` members: `Title` (settable), `TitleDetail` and
  `TitleToolTip` (extra text on the tab), `HasUnsavedChanges` (marks the
  tab), `Tick()` (each frame while open), `SaveState`/`LoadState` (a
  `PanelState` of strings, numbers, and booleans kept in the layout).
- After a hot reload, the panel is made again from the new code, in the
  same place; its fields are gone, so keep what matters in its state.

## 8.3 Commands, menus, and shortcuts

A **command** is one action the user can take, from a menu, a shortcut,
or a button. One `Command` object per action keeps them all agreeing on
what it does and whether it can be done now.

```csharp
public override void Start(EditorContext editor)
{
    editor.Commands.Add(new Command("MyGame.DropToGround", "Drop to Ground",
        () => DropSelectedToGround(editor),
        canExecute: () => editor.Selection.Count > 0)
    {
        Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.G),
    }, menu: "Tools/My Game");

    editor.Commands.Add(new Command("MyGame.ShowSpawns", "Show Spawn Points", ToggleSpawns)
    {
        IsChecked = () => _showSpawns,        // a check mark in the menu
    }, menu: "View");
}
```

- `menu` is the menu path the item goes in: `"Tools"` (the default),
  `"Tools/My Game"` (a submenu), `"Edit"`, `"View"`; `null` for no menu
  item (shortcut only, or a toolbar button).
- `canExecute` greys the item out and blocks the shortcut when false.
- `CurrentTitle` gives a title that follows state ("Stop Standalone").
- A shortcut already used by another command is left off, with a
  warning; the command still runs from its menu.
- Shortcuts go by key code, as the user's keyboard layout labels keys.

## 8.4 Changing the scene

Changes an extension makes to the scene should be **undo steps**, like
the Inspector's. `editor.Scene` does that for you:

```csharp
static void DropSelectedToGround(EditorContext editor)
{
    if (editor.Scene.World is not { } world)
    {
        return;
    }
    editor.Undo.BeginGroup("Drop to Ground");   // one undo step for them all
    foreach (Entity entity in editor.Selection.All)
    {
        if (world.Has(entity, Components.Of<LocalTransform>()))
        {
            LocalTransform t = world.Read<LocalTransform>(entity);
            t.Position.Y = 0;
            editor.Scene.Edit(entity, t, "Drop to Ground");
        }
    }
    editor.Undo.EndGroup();
}
```

| Call | Does (each one undo step) |
|---|---|
| `Edit<T>(entity, value, title)` | Sets a component the entity has |
| `Add<T>(entity, value, title)` | Adds a component it hasn't, with a value |
| `Remove<T>(entity, title)` | Removes a component |
| `Create(name, parent)` | A new named entity, under a parent or at the top |
| `Destroy(entity)` | Destroys it and what's under it |
| `SetParent(entity, parent, index)` | Moves it in the tree, keeping where it is in the world |
| `Rename(entity, name)` | Names it |

These record each change from the component's saved (JSON) form, exactly
as the Inspector does, so only `[Serialized]` components can be changed
this way; that's what makes undo, prefabs, and saving all see the
change. `editor.Scene.World` is the world the editor shows (the playing
one while playing); `editor.Scene.Path` is the open scene's file.

Reading is direct: `world.Read<T>(entity)`, queries, and so on (chapter
2). Write through `editor.Scene` so the change can be undone and saved.

### The Hierarchy's Create menu

```csharp
editor.Scene.AddCreate("My Game/Spawn Point", parent =>
{
    Entity spawn = editor.Scene.Create("Spawn Point", parent);
    editor.Scene.Add(spawn, LocalTransform.Identity, "Create Spawn Point");
    editor.Scene.Add(spawn, new SpawnPoint { Team = 1 }, "Create Spawn Point");
    editor.Selection.Set([spawn]);
});
```

The callback gets the entity that was right-clicked (the new entity's
parent), or none.

### Reacting to the editor's own changes

Before and after the editor duplicates, renames, or deletes entities, it
raises events an extension can use to keep its own data consistent:

```csharp
editor.Scene.Deleting += change =>
{
    if (change.Entities.Any(IsQuestGiver))
    {
        SceneChangeHold hold = change.Hold();   // wait for the answer
        editor.Ask("Delete a quest giver? Quests referring to it will break.",
            ["Delete", "Cancel"], answer => { if (answer == 0) hold.Go(); else hold.Cancel(); });
    }
};

editor.Scene.Duplicated += copies =>
{
    foreach ((Entity original, Entity copy) in copies)
    {
        // runs inside Duplicate's undo step: one undo takes both back
    }
};
```

`SceneChange` (for `Duplicating`, `Renaming`, `Deleting`) has the
`Entities`, the `NewName` for a rename, `Cancel()`, `Hold()` to wait for
a question's answer, and `Then(action)` to add work inside its undo
step. The after-events are `Duplicated` (originals and copies),
`Renamed` (entity, before, after), and `Deleted` (scene IDs).

### Opening entities in an editor

`editor.Scene.AddOpener<T>(id, title, open)` adds an "Open" button to
component `T`'s Inspector card and an "Open in *title*" item in menus,
calling `open(entity)`. A title that starts with "Edit " is the menu item
itself, "Edit Particle Effect". The Tilemaps plugin uses it to enter map mode
from a tilemap's components. To open a workspace tab, use
`Workspaces.OpensComponent<T>` instead (§8.9).

## 8.5 Undo

`editor.Undo` is the undo history of the document in front (the scene,
or a prefab in its own tab).

- `BeginGroup(title)` … `EndGroup()` merges everything between into one
  step: a drag, or a command touching many entities. Groups nest; only
  the outermost makes a step.
- `CanUndo`, `CanRedo`, `Undo(world)`, `Redo(world)`, `UndoCount`,
  `IsDirty`, `Changed`.
- The history keeps the last 500 steps.

For a change `editor.Scene` and `editor.Assets` don't cover (state of
your own), write an `UndoStep`:

```csharp
sealed class WeatherStep(WeatherSettings settings, float before, float after)
    : UndoStep("Change Rain")
{
    public override bool ChangesScene => false;   // doesn't mark the scene unsaved

    public override void Undo(World world) => settings.Rain = before;

    public override void Redo(World world) => settings.Rain = after;
}

// Do it and record it:
editor.Undo.Do(new WeatherStep(settings, settings.Rain, 0.8f), world);
// Or record one already done:
editor.Undo.Push(step);
```

## 8.6 The Inspector

### Custom component cards

A **component drawer** replaces the body of a component's card in the
Inspector:

```csharp
public sealed class CharacterDrawer : Drawer<Character>
{
    private readonly Label _power = new();

    // Once, when the card is made.
    public override UIElement Build(DrawerContext<Character> context)
    {
        StackPanel body = new() { Spacing = 4 };
        body.Add(_power);
        // The generated editors for chosen fields, placed where you like.
        foreach (string field in (string[])["Strength", "Agility", "Pace"])
        {
            if (context.Default(field) is { } editor)
            {
                body.Add(editor);
            }
        }
        Button reset = new("Reset Stats");
        reset.Clicked += _ => context.Set(new Character(), "Reset Stats");
        body.Add(reset);
        return body;
    }

    // Every frame: show the current value.
    public override void Update(DrawerContext<Character> context)
    {
        Character c = context.Value;
        _power.Text = $"Power {c.Strength * 2 + c.Agility}";
    }
}

// In Start:
editor.Inspector.AddComponentDrawer(() => new CharacterDrawer());
```

`DrawerContext<T>` members:

| Member | Is |
|---|---|
| `Value` | The value now, read again each frame |
| `Set(value, title)` | Sets it, as one undo step |
| `BeginChange(title)`, `EndChange()` | Several sets (a drag) as one step |
| `Default(field)` | The generated editor for one field, to place in your UI; it edits that field as it would anywhere |
| `Curves((field, name), …)` | One graph for several `SmallCurve` fields, with a strip under it for each `SmallColorRamp`; each called `name` there |
| `Section(name, content, …)` | A section that folds, closed at first, holding what you give it |
| `IsOverridden(field)` | Whether a field (or, with null, the whole value) differs from the prefab's, on an instance |
| `Entity` | The entity it's on (none for an asset's import settings) |
| `Label` | Its name in the Inspector |
| `Editor` | The `EditorContext` |

Multi-selection, prefab overrides, and undo all keep working, because a
drawer only sets values through its context.

Without a drawer, each `SmallCurve` field has a graph of its own. `Curves` puts
those that belong together on one, as a `Ribbon`'s are:

```csharp
body.Add(context.Curves(("WidthOverLife", "Width"), ("OpacityOverLife", "Opacity"), ("ColorOverLife", "Color")));
```

It keeps each curve's values within its field's `[Range]`, adds no point past
the 8 one holds, and makes a drag one undo step. On a prefab instance a changed
curve's name is marked, and right-clicking it offers Revert and Apply to Prefab.

### Custom fields

A **field drawer** draws every field of a `[Serialized]` type, wherever
it appears, in any component:

```csharp
[Serialized]
public partial struct DamageRange { public float Min; public float Max; }

public sealed class DamageRangeDrawer : Drawer<DamageRange>
{
    private readonly Label _text = new();
    public override UIElement Build(DrawerContext<DamageRange> context) => _text;
    public override void Update(DrawerContext<DamageRange> context) =>
        _text.Text = $"{context.Value.Min:0.#} – {context.Value.Max:0.#}";
}

editor.Inspector.AddFieldDrawer(() => new DamageRangeDrawer());
```

A **named drawer** draws only fields that ask for it, so one type can be
drawn differently in different places:

```csharp
[Component, Serialized]
public partial struct Door
{
    [Drawer("MyGame.Angle")] public float OpenAngle;   // this float only
}

editor.Inspector.AddDrawer("MyGame.Angle", () => new AngleDialDrawer());   // a Drawer<float>
```

When the extension stops, its drawers go, and the Inspector shows the
generated fields again.

### Required components and warnings

```csharp
// When a CharacterController is added in the editor, set up what it
// requires first, with values that suit it (in the same undo step).
editor.Inspector.SetUpRequired<CharacterController>(entity =>
{
    editor.Scene.Add(entity, CharacterController.Body(), "Add Component");
    editor.Scene.Add(entity, CharacterController.Capsule(0.4f, 2.1f), "Add Component");
});

// A warning on a card, while there's something to warn about.
editor.Inspector.AddWarning<RigidBody>((world, entity) =>
    HasCollider(world, entity) ? null : "A body needs a collider to collide.");
```

`SetUpRequired` runs before the component's `[RequiresComponents]` are
added with defaults: components it already added (with `Scene.Add`,
which leaves alone one the entity has) are kept, and only the rest get
defaults.

## 8.7 Viewport tools

A **tool** handles the viewport's pointer and keys while it's active:
Move, Rotate, and Scale are tools, and so is map mode's painting. An
extension's tools join them in the toolbar.

```csharp
using System.Numerics;

/// <summary>Click a surface to move the selected entity onto it.</summary>
public sealed class PlaceTool(EditorContext editor) : ViewportTool("MyGame.Place", "Place on Surface")
{
    private Vector3? _hover;

    public override string? Icon => "map-pin";

    public override bool PointerDown(ToolView view, ToolPointer pointer)
    {
        if (pointer.Button != PointerButton.Left || editor.Selection.Selected.IsNull)
        {
            return false;   // not handled: the viewport does its usual thing
        }
        Entity entity = editor.Selection.Selected;
        view.PickSurface(pointer.Position, hit =>
        {
            if (hit is { } point && editor.Scene.World is { } world)
            {
                LocalTransform t = world.Read<LocalTransform>(entity);
                t.Position = point;
                editor.Scene.Edit(entity, t, "Place on Surface");
            }
        });
        return true;
    }

    public override void PointerMove(ToolView view, ToolPointer pointer) =>
        view.PickSurface(pointer.Position, hit => { _hover = hit; view.Redraw(); });

    public override void Draw(ToolView view, ToolCanvas canvas)
    {
        if (_hover is { } point && canvas.WorldPoint(point) is { } at)
        {
            canvas.Circle(at, 6, new Vector4(1, 0.8f, 0.2f, 1), stroke: 2);
        }
    }
}

// In Start:
editor.Tools.Add(new PlaceTool(editor), new Shortcut(KeyModifiers.None, Keycode.T));
```

`ViewportTool` methods (override what you need):

| Method | Called |
|---|---|
| `Activated(view)`, `Deactivated(view)` | When it's switched on and off |
| `PointerDown`, `PointerMove`, `PointerUp`, `Wheel` | Pointer events; return true from `PointerDown`/`Wheel` when handled |
| `KeyDown(view, key)` | Keys while the viewport has focus; true when handled |
| `Draw(view, canvas)` | Each time the viewport draws, over the scene |
| `Delete()` | Edit > Delete while it's active: delete its own selection (a point), true if it did |

`ToolPointer` has the `Position` (viewport pixels), `Button`,
`Modifiers` (`Ctrl`, `Shift`, `Alt`), and `Wheel`. `ToolView` has:

| Member | Does |
|---|---|
| `Camera`, `Size`, `View` | The editor camera, the viewport's size, the scene view |
| `Ray(at)` | A world-space ray through a pixel |
| `OnPlane(at, plane)` | Where that ray meets a plane |
| `Project(point)` | A world point's pixel (null behind the camera) |
| `PickEntity(at, then)`, `PickSurface(at, then)` | What entity, or which surface point, is under a pixel (answered from the GPU a frame later, hence the callback) |
| `SelectAt(at)` | Selects as a plain click would |
| `Redraw()` | Asks for the viewport to draw again |

`ToolCanvas` draws in pixels (`Line`, `Rect`, `Circle`, `Image`,
`Text`) and in the world (`WorldLine`, `WorldPoint`), with `Canvas` for
anything else. `editor.Tools.Activate(id)` switches tools from code
(`"Scene.Move"` is the default tool).

## 8.8 Gizmos and overlays

A **gizmo** draws over every viewport while the selected entity has a
component, whatever tool is active. The Lights2D plugin draws a 2D
light's range this way:

```csharp
editor.Scene.AddGizmo<SpawnPoint>((entity, view, canvas) =>
{
    if (editor.Scene.World is not { } world) return;
    Vector3 at = world.ComputeWorldTransform(entity).Translation;
    float radius = world.Read<SpawnPoint>(entity).Radius;
    const int segments = 32;
    for (int i = 0; i < segments; ++i)
    {
        float a = MathF.Tau * i / segments, b = MathF.Tau * (i + 1) / segments;
        canvas.WorldLine(at + new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * radius,
                         at + new Vector3(MathF.Cos(b), 0, MathF.Sin(b)) * radius,
                         1.5f, new Vector4(0.3f, 0.9f, 0.4f, 1));
    }
});
```

An **overlay** runs every frame before the views render, given the
world they show, and adds debug lines for everything, not just the
selection. The Physics plugin draws every collider this way when
View > Colliders is on:

```csharp
editor.Scene.AddOverlay(world =>
{
    if (!editor.Scene.ShowsColliders) return;
    // add debug lines for each collider in `world`, in editor.Scene.ColliderColor
});
```

`ShowsColliders` and `ShowsQueries` are the View menu's switches, and
`ColliderColor`, `QueryHitColor`, and `QueryMissedColor` the editor's
colours for them, so a plugin's debug drawing matches the editor's.

### Icons and controls in the Viewport

Some components have nothing to see or click: a spawn point, an effect that
isn't playing. `editor.Scene.AddIcon<T>()` draws the component's icon (its
`[ComponentIcon]`) where each entity with it is, and a click on it selects the
entity.

`editor.Scene.AddViewportControls<T>(create)` shows controls in the
Viewport's top right corner while the selected entity has the component. The
Particles plugin has Restart, Pause, and a speed there:

```csharp
editor.Scene.AddIcon<SpawnPoint>();
editor.Scene.AddViewportControls<SpawnPoint>(() =>
{
    Button spawn = new("Spawn");
    spawn.Clicked += _ => Spawn(editor.Selection.Selected);
    return spawn;
});
```

`create` is called as such an entity is selected, once for each view. Presses
on the controls don't reach the scene. `editor.IsPlaying` says whether the
game is running in the editor.

## 8.9 Workspaces

A **workspace** is a tab with a layout of its own, opened for something:
an entity, an asset, or nothing in particular. The Character workspace
in the Walker sample shows a character's model in a preview, with its
animation clips to play and scrub.

```csharp
public sealed class CharacterWorkspace : Workspace
{
    private readonly StackPanel _clips = new() { Spacing = 2 };

    public CharacterWorkspace(EditorContext editor) : base("Character")
    {
        // A world of its own, with lights and a camera, drawn in the tab.
        Preview = new PreviewView();
        if (editor.Scene.World is { } world && world.Has(Entity, Components.Of<Animator>()))
        {
            AssetId model = world.Read<Animator>(Entity).Skeleton;
            Entity shown = Preview.Load(model);
            Preview.World.Set(shown, new Animator { Skeleton = model, Speed = 1 });
            Preview.Frame();   // point the camera at what was loaded
        }
        StackPanel side = new() { Spacing = 6, Margin = new Thickness(8), Width = 220 };
        side.Add(_clips);
        Arrange(left: null, center: Preview, right: side);
    }

    public PreviewView Preview { get; }

    public override void Tick() { /* follow the animation each frame */ }

    public override void Closed() => Preview.Dispose();
}

// In Start:
editor.Workspaces.Add("Characters.Character", "Character", () => new CharacterWorkspace(editor));
editor.Workspaces.OpensComponent<Character>("Characters.Character");   // Inspector's Open button
editor.Workspaces.OpensAssets("Characters.Character", ".crmesh");      // or double-clicking an asset
```

- `Entity` and `Asset` are what it was opened for (set before the
  constructor runs, so the constructor can read them).
- `Arrange(left, center, right, bottom)` lays out the tab: side panels
  around a centre, the bottom under them all. For any other shape, build it
  from `SplitPanel`s and give `Arrange` the outermost (below).
- `Toolbar` is a row at the top: `Toolbar.Add(command, icon)` adds a
  button for a `Command`, `Toolbar.Add(element)` anything else.
  `Commands` is the tab's own command registry, whose shortcuts work
  while the tab is in front.
- `AllowsSeveral` (false by default) gives each entity or asset a tab of
  its own; otherwise the one tab moves to what was opened last.
- `KeepOpen()` is asked each frame; return false once what the tab is for
  is gone, and it closes.
- `Unsaved` is what the tab holds that isn't saved, for a workspace that
  keeps its own changes: override it to return an `UnsavedWork`, its name and
  how to save it, or null. The tab is marked while there is some, and closing
  the tab or the editor asks.
- `Document` set to an `EditorDocument` gives the tab its own selection
  and undo history (as a prefab's tab has).
- `editor.Workspaces.Open(id, entity | asset)` opens one from code;
  `Close(workspace)` closes it.

`PreviewView` is a small scene view with its own world, key and fill
lights, and camera: `Load(asset)` places a model or prefab, `Frame()`
fits the camera to it, `Is2D` and `ViewHeight` for 2D, `IsRunning` and
`Speed` for its clock (animation and systems), `BackgroundColor`,
`ShowsGrid` for the floor's grid (upright in 2D), and `ShowsOverdraw` for how many particles
are drawn over each pixel in place of the picture.
Dispose it when the workspace closes.

### Laying out a tab your own way

A `SplitPanel` is a box divided into parts by dividers that can be dragged,
side by side or stacked. A part can be any element, another `SplitPanel` too.
Here, a preview over its curves, and a column of two at the right:

```csharp
SplitPanel left = new("left", Orientation.Vertical);
left.Add(preview, 0.65f);
left.Add(curves, 0.35f);

SplitPanel right = new("right", Orientation.Vertical);
right.Add(emitters, 0.3f);
right.Add(settings, 0.7f);

SplitPanel all = new("all", Orientation.Horizontal);
all.Add(left, 0.75f);
all.Add(right, 0.25f);
Arrange(all);
```

The number is the share of the room a part starts with. Where the dividers are
left is remembered by each split's name, so keep the names the same between
versions. Two splits with one name in a tab are an error.

### Showing details in the Inspector

A tab can show what's chosen in it in the Inspector, as an entity's components
are, which leaves more of the tab for its main view:

```csharp
InspectorTitle = "Properties";
InspectorTitleDetail = emitter.Name;   // "Properties > Fire"
InspectorContent = settings;           // any element, kept and changed as you like
```

The Inspector shows it while the tab is the one being worked in: opened,
brought to the front, or clicked in. Selecting an entity or asset, or clicking
in the Hierarchy or Viewport, shows the selection again. Keys pressed in it go
to the tab's `Commands`, so Ctrl+Z undoes the tab's edits. The Inspector
scrolls, so the element needn't.

### Curves and color ramps

`CurveGraph` edits numbers that change over time, `Curve`s, together on one
graph, each a `CurveLine` with a name, a color, and the least and most it can
be. `ColorRampEditor` edits a `ColorRamp`. The Particles plugin has one of each
for a particle's life:

```csharp
CurveGraph graph = new();
graph.Add(new CurveLine("Volume", new Vector4(0.2f, 0.55f, 0.93f, 1), least: 0, most: 1) { Curve = sound.Volume });
graph.CurveChanged += line => Edit(line.Curve, joins: graph.IsDragging);
```

After changing a line's `Curve` yourself, call `Refresh()`. While `IsDragging`,
the changes are one edit: make them one undo step.

## 8.10 Assets

`editor.Assets` reads and writes the project's assets, and extends the
Assets panel.

### Writing files

```csharp
// Writes Assets/Stats/Walker.json as one undo step (undo writes the old
// contents back, or deletes a file that wasn't there), then imports it.
editor.Assets.WriteText("Stats/Walker.json", json, "Save Walker Stats");

if (editor.Assets.CanWrite("Dialogue:Lines/Intro.dialogue")) { … }   // false in a compiled plugin
editor.Assets.Delete("Stats/Old.json", "Delete Old Stats");

// Bring outside files in, as a drop on the Assets panel does (asking the same questions):
editor.Assets.Import(files, "Textures", imported => { … });
```

`Write`, `WriteText`, and `Delete` take paths relative to `Assets/` (or
a plugin's, `Name:path`) and refuse paths that leave it. `ApplySettings`
saves an asset's import settings and reimports it (a texture made a
sprite); `Reimport(asset)` reimports after you wrote a file some other
way. `Database` is the asset database (finding assets, their kinds,
sub-assets, and what they are: below); `Project` the open project. `Texture(asset)` gives a
texture's GPU handle to draw in a panel or overlay, loaded on first
asking and released when the extension stops.

### What an asset is like

The database answers from the imported file, at once, with nothing loaded
on the GPU:

```csharp
AssetDatabase assets = editor.Assets.Database!;
float? seconds = assets.LengthOf(clip);          // an animation clip, a sprite clip, or a sound
(Vector3 Min, Vector3 Max)? box = assets.BoundsOf(model);
(int Width, int Height)? size = assets.PixelSizeOf(texture);
```

Each gives null for an asset of another kind, or one not imported yet or
whose import failed; after a reimport it gives the new answer. A length is
at the clip's own speed. Bounds are in meters in the model's own space, all
its meshes where the model places them, and a skinned model's in its bind
pose: an animation can reach outside them. They are a box around each
mesh's own box, so a turned part can make them a little larger than the
shape. A pixel size is the imported texture's. The database also gives a
model's `MeshNamesOf`, `BoneNamesOf`, and `HasSkeleton`. A game can't ask
these while it runs: the database is the editor's.

### The Assets panel's menus

```csharp
// Right-click > Create > Conversation: the person names the file, starting
// from the name given, then this is called with the path to write.
editor.Assets.AddCreate("Conversation", "New Conversation.dialogue",
    path => editor.Assets.WriteText(path, "{ \"Lines\": [] }", "Create Conversation"));

// One that asks for more than a name opens its own window instead, given
// the folder new files go in and the asset clicked (null for a folder).
editor.Assets.AddCreate("Conversation from Script…", (folder, clicked) => ShowImportWindow(folder));

// An item on matching assets' right-click menu, optionally with a check mark.
editor.Assets.AddMenuItem("Dialogue/Count Lines",
    shows: asset => asset.Path.EndsWith(".dialogue", StringComparison.Ordinal),
    run: asset => editor.Log($"{asset.Path}: {CountLines(asset)} lines"));
```

The name is checked before your code runs: it isn't taken, a file can have it,
and it has the extension you gave. Nothing is called if the person cancels.

### Lists of materials

A component's field says which materials it takes with `[MaterialFor]`
(chapter 3). A list your own panel builds asks for each:

```csharp
foreach (AssetEntry asset in database.Assets.Where(asset =>
    editor.Assets.IsMaterialFor(asset.Id, MaterialUse.Sprite))) { /* … */ }
```

`MaterialUse` is `Mesh`, `Sprite`, or `Particle`. It's false for any other
kind of asset, and for a material that isn't imported.

### Opening assets in your editor

```csharp
// Double-clicking a .dialogue (or Open With) calls this:
editor.Assets.AddOpener("Dialogue.Editor", "Dialogue Editor", [".dialogue"],
    asset => editor.Workspaces.Open(DialogueWorkspace.Id, asset.Id));
```

Kinds are importers' names (`"Texture"`, `"Tileset"`) or file
extensions (`".crtilemap"`).

### Previews and thumbnails

```csharp
// How assets of a kind show in the preview pane and as thumbnails:
editor.Assets.AddPreview("Tilemap", (world, asset) =>
{
    Entity root = world.CreateEntity(Components.Of<LocalTransform>());
    // …place entities that show the asset…
    return new AssetPreview(root, Min: new Vector3(-5, -5, 0), Max: new Vector3(5, 5, 0));
});
```

Return the root with its bounds (in the root's space), which the view
frames; null when the asset can't be shown.

### Knowing when assets change

`Changed` (imported, added, moved, or removed), `Reimported` (per
asset, after the editor reloaded it: reload your own runtime data for
it), and `SettingsApplied` (the person applied import settings, with
the settings before; the Sprite Sheet Editor opens when a texture
becomes a sprite this way).

### Importers

Importers for new file kinds are classes in an editor assembly, found
by type; chapter 5, §5.6 shows how to write one.

## 8.11 Dialogs, files, and messages

```csharp
editor.Ask("Overwrite the existing stats?", ["Overwrite", "Keep Both", "Cancel"], choice =>
{
    // 0 is the first (primary) button; -1 if closed with Escape
});

editor.ChooseFile("Spreadsheets", ["csv"], path =>
{
    if (path is not null) ImportStats(path);
});

editor.Status = "Baking navigation…";
editor.LogWarning("3 spawn points are outside the level");
Vector4 accent = editor.Theme.Color("accent");   // read colours as you draw: the theme can change
```

`editor.Root` is the main window's UI root, for an extension's own
popups.

## 8.12 Testing extensions

The official plugins check their extensions with self-checks that run
inside the editor, headless, in CTest: an assembly beside the editor
assembly (`<Name>.Editor.Checks.dll`) that clicks through the
extension's UI and checks the results. The editor's own checks (dozens
of them, from the Inspector to map mode) are written the same way, and
are the best examples of driving the editor from code.
