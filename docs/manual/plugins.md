# 7. Plugins

A **plugin** is a package of game code, editor code, native code, and
assets, in a folder of its own, that a project uses. This chapter covers
why you'd make one, how one is laid out, how it's built, loaded, and
hooked in, and how to share it.

## 7.1 Why make a plugin

Everything a plugin can do, a project's own `Code/` can do too: the same
components, systems, services, editor extensions, and native modules.
The difference is the **boundary**. Put something in a plugin when:

- **It's reused between projects.** A dialogue system, a quest log, a
  camera rig, or an editor tool you want in every game. A plugin's folder
  is copied into another project's `Plugins/` and works there unchanged,
  assets and all.
- **It's a self-contained feature.** A plugin can only use the engine and
  the plugins it declares (§7.3). That keeps a feature from quietly
  depending on one game's code, and makes what it needs explicit.
- **It's shared without its source.** A plugin can be built into
  assemblies (§7.6) and handed to others, who use it but can't change it.
- **It's optional.** A project uses the plugins in its `Plugins/` folder
  and the official ones it ticks; taking a plugin out removes everything
  it added.

Crucible uses plugins the same way for its own optional features. The
**official plugins** ship with the editor:

| Plugin | Adds | Uses |
|---|---|---|
| Physics | 3D physics on Box3D: bodies, colliders, joints, queries, hitboxes | |
| Physics2D | 2D physics on Box2D: bodies, colliders, chains, joints, queries, hitboxes | |
| CharacterController | A capsule character that walks, steps, and slides | Physics |
| CharacterController2D | The same in 2D | Physics2D |
| Tilemaps | Map mode, the Palette, tilesets, tilemap drawing and collision | Physics2D |
| Foliage | Grass and small plants over the ground | |
| Particles | Fire, smoke, sparks, and weather, and materials for them | |
| Lights2D | Gizmos for 2D lights in the viewport | |
| SpriteSheets | The Sprite Sheet Editor: slicing textures into sprites | |
| SpriteEffects | Ready sprite materials: a flash, an outline, a dissolve (§11.6); assets only, no code | |
| Steam | Steamworks: achievements, cloud saves, Steam Input, the overlay | |

A game that doesn't use physics doesn't load Box3D; a 3D game doesn't
load tilemaps.

## 7.2 Making one

A project's plugin is a folder in its `Plugins/`, named after the
plugin, holding a manifest:

```
MyGame/
  Plugins/
    Dialogue/
      Dialogue.crplugin          the manifest: this is what makes it a plugin
      Code/                      runtime C#
        DialogueRunner.cs
        Speaker.cs
        Editor/                  editor C#: any folder named Editor
          DialogueExtension.cs
          DialogueImporter.cs
      Native/                    optional C++
        Lipsync.h
        Lipsync.cpp
      Assets/                    its assets, with their sidecars
        Icons/Talk.png
        Icons/Talk.png.crmeta
```

The manifest, `<Name>.crplugin`, is JSON:

```json
{
  "Name": "Dialogue",
  "Version": "0.1.0",
  "Description": "Branching conversations, with speakers and choices.",
  "Uses": ["Physics"]
}
```

| Field | Meaning |
|---|---|
| `Name` | Must match the folder's name. Letters, digits, and `_`, not starting with a digit, since it names assemblies and namespaces |
| `Version` | The plugin's own version: shown, not checked |
| `Description` | One line, shown in File > Plugins… |
| `Uses` | Other plugins it needs, by name: official or the project's own |
| `SharedAssets` | Folders of its `Assets` that show in the Assets panel for everyone who uses it: `["Models"]` (below) |
| `Crucible` | The Crucible version a compiled plugin was built with (§7.6); absent or empty for source |

A plugin is turned on by being there: every plugin in `Plugins/` is
used. File > Plugins… lists them, with their versions and any problems.

The parts:

- **`Code/`** builds into the plugin's runtime assembly, `Dialogue.dll`:
  components, systems, and services, registered by the same generators as
  a game's (chapters 2 and 3). Name your namespace as you like; the
  plugin's name is a good choice.
- **`Code/**/Editor/`** folders build into `Dialogue.Editor.dll`:
  editor extensions, inspectors, tools, importers (chapter 8).
- **`Native/`** builds into a native module, `Dialogue.Native` (.so or
  .dll), exactly as a project's (chapter 6, §6.6). Its `CRUCIBLE_EXPOSE`
  bindings go into the runtime assembly, so a plugin with C++ always has
  one, even with no C# of its own.
- **`Assets/`** are the plugin's assets, named by the plugin and a colon:
  `Dialogue:Icons/Talk.png`. They keep their IDs wherever the folder
  goes, are offered by asset fields like any other, and are packed like
  the game's when reachable. Assets game code loads by ID go in the build
  settings' include list as `Dialogue:Icons`.

**In the Assets panel** a plugin doesn't show: most plugins' assets are
their own business. There are two ways to change that.

- **Working on a plugin**, tick **Show in Assets** under it in
  File > Plugins…. All of its assets then show, as a folder beside the
  project's. If it has no `Assets` folder yet, it gets one. The tick is
  kept in your editor settings, for this project, so nobody else is
  affected. Official plugins don't have one.
- **Making a plugin whose assets others should use**, list the folders in
  the manifest: `"SharedAssets": ["Models", "Textures/Walls"]`. Those
  folders and everything in them show for everyone, under the plugin's
  name. The rest stays hidden: here `Textures` shows, holding only
  `Walls`. Paths are within `Assets`, with `/`, and capitals must match.
  One that isn't there is a warning in the Log when the project opens.

While only its shared folders show, nothing can be made or dropped in a
source plugin outside them, and a shared folder can't be renamed or
deleted, since the manifest names it. What's inside one can be changed as
usual, and Show in Assets lifts both limits. A compiled plugin's assets
can't be changed at all.

## 7.3 Dependencies and load order

`Uses` decides both what a plugin's code may reference and the order
things load:

- A plugin's code references the plugins it uses, and nothing else:
  not the game, not other plugins. Its C++ may include their headers.
- **The game references every plugin**, so game code uses plugin types
  directly.
- Plugins load after the plugins they use, then by name; the game loads
  last. So a plugin's components, systems, and services are registered
  before the game's, and before the plugins that use it.

A plugin that can't be used is left out, with the reason in the Log:

- "Quests uses Inventory, which isn't in Plugins/"
- "Dialogue and Quests use each other"
- "Quests is compiled and uses Dialogue, which is source: build Dialogue
  too" (a compiled plugin can't depend on one that reloads under it)

## 7.4 How it's built and loaded

**Source plugins build with the game.** Each plugin with code gets a
generated project in every variant of the game's build (the editor's,
packages', NativeAOT's), plus an editor project for its `Editor` folders.
The game's editor project references them all, so one `dotnet build`
builds everything, and the up-to-date check covers plugins' manifests,
sources, and assemblies.

**In the editor**, source plugins load into the game's collectible load
context before the game, and their editor assemblies after it; they
reload with the game when any of it is saved, with their components'
values migrated (chapter 6, §6.3). So writing a plugin has the same
instant feedback as writing game code.

**Native modules** load first, before any C#: the project's plugins'
modules, each after the plugins it uses, then the game's own (chapter 6,
§6.6). A module loads once per process; changing it needs a restart.

**In a packaged game**, nothing reflects over assemblies to find plugins.
The editor writes the game's plugin list, in load order, into the game's
build as an assembly attribute; the game loader reads it and registers
each plugin's components, systems, and services before the game's. This
doesn't depend on game code mentioning the plugin (a reference nothing
uses is dropped from a compiled assembly, which would otherwise lose a
plugin that only adds systems). Under NativeAOT, each plugin is compiled
in, and each is a root for trimming so nothing it registers is removed.
Native modules are listed in load order for JIT packages, and linked in
for NativeAOT, each module's entry points renamed so they can sit side
by side in one executable (up to 32 modules).

## 7.5 Hooking into the editor

A plugin's editor assembly contains one or more **editor extensions**:
classes deriving from `EditorExtension`. The editor makes each (with its
public parameterless constructor) and calls `Start` every time the
project's code loads, in order of their full names:

```csharp
using Crucible.Editor;

namespace Dialogue.Editor;

public sealed class DialogueExtension : EditorExtension
{
    public override void Start(EditorContext editor)
    {
        editor.Panels.Add("Dialogue.Graph", "Dialogue", () => new DialogueGraphPanel(editor));
        // Assets panel > right-click > Create > Conversation…, given the folder it goes in.
        editor.Assets.AddCreate("Conversation…", (folder, clicked) => CreateConversation(editor, folder));
        editor.Inspector.AddComponentDrawer(() => new SpeakerDrawer());
    }

    public override void Stop()
    {
        // Only for things the extension started itself (a thread, a file watcher).
    }
}
```

Everything added through the `EditorContext` is remembered, and taken
out again automatically before the code unloads (a reload, or closing the
project). So an extension never has to undo its own registrations, and a
reload can't leave a stale panel or menu item behind. `Stop` is only for
things the extension started on its own.

Chapter 8 covers every extension point in depth: panels, workspaces,
tools, commands and menus, the scene and asset APIs, inspectors and
drawers, importers, gizmos.

### Settings of its own

A plugin can have a section in **File > Project Settings…**: a struct in its
runtime assembly, marked with the section's name.

```csharp
using Crucible.Assets;
using Crucible.Serialization;

namespace Dialogue;

[ProjectSettings("Dialogue")]
public partial struct DialogueSettings
{
    [Header("Text")]
    [Range(1, 200), Tooltip("Letters shown a second")]
    public float Speed = 40;

    public DialogueSettings()
    {
    }
}
```

- **It's drawn as a component is,** with the same hints (§2.4): ranges,
  tooltips, headings, assets, sorting layers.
- **Read it with `ProjectSettings.Get<DialogueSettings>()`,** in the editor and
  in a game. In a game the values never change while it runs. In the editor,
  `EditorContext.SettingsChanged` says when to read them again.
- **The project file keeps only what differs** from the values the struct
  starts with, under `"Settings"` and the section's name. So a later version
  of the plugin can improve a starting value, and every project that left it
  alone gets the better one. A plugin that's turned off keeps its values there.
- **Renaming a field** works as in a component: `[FormerlyNamed]`, or a
  version and a `Migrate`. A value that can't be read is an error in the log,
  and the section runs on its starting values.

The game's own code can declare settings the same way; they're listed under
the project's name. With two of one name, the first is shown, plugins before
the game, and the Log says so.

### The game's own editor code

A project's `Code/**/Editor/` folders are an editor assembly too
(`MyGame.Editor.dll`), with extensions that start the same way. So the
choice between a plugin and the game's own code is only about the
boundary (§7.1), never about what's possible.

## 7.6 Compiled plugins: sharing without source

**File > Build Plugins…** lists the project's source plugins. Tick those to
build, press Build…, and choose a folder: each is built into its own
`<Name>/` there. One that doesn't build doesn't stop the others, and the Log
says what's wrong with it. (With only one plugin there's nothing to tick, so
it goes straight to the folder.) A built plugin is:

- its runtime assembly, in Release, **without `CRUCIBLE_EDITOR`** (code
  under that symbol in it is gone; editor code belongs in `Editor`
  folders);
- its editor assembly;
- its assets with their sidecars;
- its C++, if it has any, **as source**: everything in `Native/` but hidden
  files (below);
- its manifest, stamped with this Crucible's version in `Crucible`.

Put that folder in another project's `Plugins/` and it's used as it is.
Differences from a source plugin:

- **It loads once per project**, in a load context of its own shared
  with the game's, so the game's reloads leave it alone. A changed one
  needs the project opened again.
- **Its assets can't be changed** in the project using it ("Waypoints is
  a compiled plugin; its assets can't be changed here").
- **Its version is checked.** Before Crucible 1.0, a compiled plugin
  loads only when it was built with the same major and minor version
  ("Old was built for Crucible 0.0; this is 0.1. Rebuild it for 0.1");
  from 1.0, the same major version (semantic versioning). The editor API
  is free to change until 1.0.
- Its `Log.Info` messages stay in Shipping packages, because information
  messages are removed when the calling code is compiled, and it was
  compiled before the package.

### Plugins with C++

A built plugin's C# is compiled, but its C++ goes along as source, and each
project using the plugin builds it with the rest of its own. The reason is
that the two aren't alike. A C# assembly runs anywhere .NET does. A compiled
native module fits only one operating system, one kind of processor, and the
exact engine it was built with (§6.6), so a plugin carrying one would work for
some of its users and stop working at the next engine version. As source it
works wherever the game does, and it's compiled and linked as the game's own
C++ is.

What that means in practice:

- **Its users need the C++ tools** (chapter 6, §6.6). Without them the project
  still opens, and a window says what's missing and which plugins won't run.
- **They can read its C++.**
- **The C++ is part of what's built.** Build Plugins compiles it too, because
  the C# is compiled against its bindings, so an error in it fails the plugin.
- **It's read-only like the rest.** If its C++ is changed in a project using
  it, nothing happens until the project is opened again; then it's built.

## 7.7 Official plugins

Crucible's own plugins are built with the engine into a `Plugins` folder
beside the editor, each compiled and read-only, laid out as a compiled
plugin with its module prebuilt. The editor loads them all once at start
and keeps them until it quits; a project's list decides whose extensions
start and whose runtime is part of the game.

A project lists the official plugins it uses by name in its
`.crproject`'s `"Official"`. New projects start with every one ticked in
File > New Project…; File > Plugins… changes the list and reopens the
project. (In a mod project it has only the mod's own plugins: the game
chose the official ones.) The list always holds names, never "all", so an engine update
never turns on a plugin the project didn't choose. (Older project files
with `["*"]` keep it until their plugins are changed.) A project's own
plugin can't take an official plugin's name.

**Turning one off when its components are used asks first.** Its
components are listed by the scenes and prefabs using them ("Turn off
Tilemaps? Its components are removed from 2 files: …"), and turned off,
they're removed from each file: from entities, from prefab instances'
overrides, and from overrides' removed lists. This can't be undone in
the editor, so keep the files in version control.

## 7.8 A complete example: the Characters plugin

The Walker sample has a small plugin, `Characters`, that shows each part
in use:

```
samples/Walker/Project/Plugins/Characters/
  Characters.crplugin                    { "Name": "Characters", "Version": "0.1.0", "Uses": [] }
  Code/Character.cs                      the component
  Code/CharacterPaceSystem.cs            a system using it
  Code/Editor/CharactersExtension.cs     hooks the editor parts in
  Code/Editor/CharacterDrawer.cs         a custom Inspector card
  Code/Editor/CharacterWorkspace.cs      a workspace tab for editing characters
```

The component, with defaults and Inspector hints:

```csharp
[Component, Serialized]
[Category("Characters"), Description("A character's stats; Pace sets how fast it animates.")]
[Crucible.Scenes.ComponentIcon("user")]
public partial struct Character
{
    public Character()
    {
        Strength = 10;
        Agility = 10;
        Pace = 1;
    }

    [Range(1, 100)] public int Strength;
    [Range(1, 100)] public int Agility;

    [Range(0.5f, 2), Tooltip("How fast it moves: its Animator's speed while playing")]
    public float Pace;
}
```

The extension, which is all the hooking in there is:

```csharp
public sealed class CharactersExtension : EditorExtension
{
    public const string WorkspaceId = "Characters.Character";

    public override void Start(EditorContext editor)
    {
        // A workspace tab, opened from the component's menu.
        editor.Workspaces.Add(WorkspaceId, "Character", () => new CharacterWorkspace(editor));
        editor.Workspaces.OpensComponent<Character>(WorkspaceId);
        // The component's card in the Inspector, drawn by our drawer.
        editor.Inspector.AddComponentDrawer(() => new CharacterDrawer());
    }
}
```

Nothing else registers the component or the system: the generators do
(chapter 2, §2.2; chapter 3, §3.2). Copying this folder into another
project's `Plugins/` brings the component, its system, its Inspector
card, and its workspace with it. Chapter 8 walks through the drawer and
the workspace.
