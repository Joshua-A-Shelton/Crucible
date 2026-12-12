# Plugins and editor extensions

## Official plugins

Parts of the engine that not every game needs come as official plugins:
- **Physics**, **Physics2D** and **CharacterController** (3D and 2D
  characters);
- **Tilemaps**, **SpriteSheets** and **Lights2D**;
- **Steam**.

Choose them when you make a project, or later in **File > Plugins…**.
Unticking one that scenes use lists what would be removed and asks first.
An official plugin you don't use costs your game nothing
([Official plugins](../learning/official-plugins.md), [Choosing
plugins](../learning/choosing-plugins.md)).

## A game's own plugins

A plugin is a folder in the project's `Plugins/`:

```
Plugins/Characters/
  Characters.crplugin        { "Name": "Characters", "Version": "0.1.0", "Uses": [] }
  Code/                      runtime code: components, systems
  Code/Editor/               editor code: inspectors, workspaces, tools
```

- **While you write it,** a plugin is source. It builds and hot-reloads
  with the game.
- **To share it,** use **File > Build Plugin…**. That compiles it into a
  runtime assembly and an editor assembly, which another project drops
  into its own `Plugins/`.
- **Compiled plugins record their Crucible version.** One from another
  version line is refused with a message, rather than failing later.
- **`Uses`** names the plugins it needs. They load first.

See [Plugins](../learning/plugins.md). A plugin can also bring C++
([Native plugins](../learning/native-plugins.md)).

## Extending the editor

Editor code is compiled separately from the game, so a shipped game never
carries it. Put it in the game's `Code/Editor/` or a plugin's
`Code/Editor/` ([Editor assemblies](../learning/editor-assemblies.md)).
Its entry point is an `EditorExtension`:

```csharp
public sealed class CharactersExtension : EditorExtension
{
    public override void Start(EditorContext editor)
    {
        editor.Workspaces.Add("Characters.Character", "Character", () => new CharacterWorkspace(editor));
        editor.Workspaces.OpensComponent<Character>("Characters.Character");
        editor.Inspector.AddComponentDrawer(() => new CharacterDrawer());
    }
}
```

`EditorContext` is the editor's public API:

| Member | Adds |
|---|---|
| `Inspector` | Custom drawers for your components ([Custom inspectors](../learning/custom-inspectors.md)) |
| `Workspaces` | Tabs of your own, opened from a component or an asset ([Workspaces](../learning/workspaces.md)) |
| `Tools` | Viewport tools with their own handles and shortcuts ([Viewport tools](../learning/viewport-tools.md)) |
| `Panels` | Dockable panels |
| `Commands` | Menu commands with shortcuts |
| `Assets` | Openers for kinds of asset, and Create menu items |
| `Scene` | Openers for entities with a component, Create menu items, and the open scene |

The editor's own tools, such as map mode, the sprite sheet editor and
the chain editor, are built on this same API. So anything they do, your
extension can do too ([Editor tools as
plugins](../learning/editor-tools-as-plugins.md)). The Walker sample's
**Characters** plugin is a worked example: a character editor tab with
its model in a preview, its clips played and scrubbed, and a drawer for
its stats ([A game's own editor](../learning/a-games-own-editor.md)).

A plugin can bring importers for asset kinds of its own, as Tilemaps does
for tilesets and maps, and Physics2D for chains.
