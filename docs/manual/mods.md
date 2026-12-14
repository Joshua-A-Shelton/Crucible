# 13. Mods

A game can take **players' mods**: new and replaced assets, and in JIT
games new code, loaded from the player's data folder. This chapter covers
what a mod is, how a game takes them, how they load, and how modders
make them with a mod kit.

## 13.1 What a mod can do

A mod is assets, and optionally code, layered over the game:

- **Replace assets** by having the same asset ID: a retextured
  character, a rebalanced material, a different scene.
- **Add assets** of its own: new models, sounds, scenes.
- **Add code** (JIT games only): its own components, systems, and
  services, registered after the game's, exactly like a plugin's. Code
  can change scenes as they load (§13.4).
- **Bring shaders**: a mod's `.slang` files are assets like any other,
  compiled when the modder imports them.

**Mods are trusted code.** Nothing sandboxes them: a mod with code can
do anything the game can. That's the same trust players give mods in
most PC games; a game that can't accept it should stay data-only
(NativeAOT, §13.2) or off.

## 13.2 Taking mods

Mods are **opt-in**: Build Settings' "Take players' mods" (off by
default). A game with it off never looks for them. Only packaged games
load mods (not the editor's Play).

A NativeAOT game can take **data mods** only: there's no JIT to load new
code, and mods with code are refused with that reason.

## 13.3 Where mods live and how they load

```
~/.local/share/MyGame/          (%LOCALAPPDATA%\MyGame\ on Windows)
  Mods.json                     the player's list: order, and which are on
  Mods/
    BetterTextures/
      BetterTextures.crmod      the manifest
      BetterTextures.crpak      its assets
    Hardcore/
      Hardcore.crmod
      Hardcore.crpak
      Hardcore.dll              its code
```

The manifest (`.crmod`, written by Build Mod) names the mod, its version,
the game and game version it was built for, the Crucible it was built
with, mods it `Requires` or loads `After`, and whether it has code.

**At start**, a packaged game opens its archives before its code:
`Game.crpak`, its patch, then each mod's archive mounted over them **in
order**, and each mod's code loaded. The game's registrations then take
the mods' after its own (their components, services, and systems join the
game's schedule), and the start scene loads.

**Order** is the player's list, then mods not in it by name; each is
moved after the mods it requires or loads after, keeping the player's
order otherwise. **Later mods win** where two replace one asset (logged,
never fatal).

**Refused mods** are left out, with a reason the game can show:

- a manifest that doesn't read, or names another game;
- built for another major version of the game ("needs updating") or a
  newer one ("needs version x");
- built with a Crucible this one doesn't accept (before 1.0, the same
  minor version; from 1.0, the same major);
- code in a NativeAOT game;
- a required mod that isn't loaded, or a cycle of requirements;
- an archive that isn't a mod's, or code that won't load (its archive
  isn't used either).

## 13.4 A mod menu, and changing scenes

`ModLoader` is what a game's mod menu uses:

```csharp
using Crucible.Mods;

foreach (ModInfo mod in ModLoader.Installed)
{
    // mod.Name, mod.Version, mod.GameVersion, mod.Enabled, mod.IsLoaded,
    // mod.Problem ("" when fine: show it next to a refused mod)
}
ModLoader.SetEnabled("Hardcore", false);
ModLoader.Move("BetterTextures", index: 0);
ModLoader.Save();                              // writes Mods.json; applies at the next start
```

Changes apply at the next start: mods aren't loaded or unloaded while
the game runs.

A mod's code can change a scene rather than replace it whole:

```csharp
Scene.Loaded += (world, load) =>
{
    // after every scene load, before its first frame: add, remove, or change entities
};
```

## 13.5 Making mods: the mod kit

Modders don't get the game's project. They get a **mod kit**, made by
**Build > Build Mod Kit** into `Build/ModKit/`:

- `ModKit.json`: the game's name, version, Crucible version, whether it
  takes code, and its official plugins;
- `Assemblies/`: the game's code and its plugins', compiled, to build
  against (and to run in the mod project's Play);
- `Game.crpak`: the game's cooked assets;
- `Catalog.json`: every asset's path, kind, sub-assets, and references,
  so the editor can list them.

A modder makes a **mod project** with **File > New Mod Project…**,
naming the kit. In it:

- The game's assets are listed **read-only** under `Game:`, cooked, so
  scenes and prefabs can use them and Play runs the game's systems with
  the mod's.
- **Replace in Mod** (an asset's menu) copies a game scene or prefab into
  the mod with its ID, to edit; another kind (a texture, a sound) is
  replaced by a file the modder picks, given the game asset's ID.
- **Build > Build Mod** writes `Build/Mod/<Name>/`: the mod's code built
  without `CRUCIBLE_EDITOR`, against the kit's assemblies; an archive of
  the mod's own assets, what they reach that the game hasn't, and what it
  replaces; and the manifest. Players copy that folder into their `Mods/`.

A kit's limits, for now:

- It holds what the game's scenes, input actions, and include list
  reach, not its DLC.
- Its assemblies are the editor's build, so a mod can see code under
  `CRUCIBLE_EDITOR` that won't exist at run time (and fails if it uses
  it).
- The game's C++ isn't in it, so a mod project's Play can't call it.
- A mod can't yet ship plugins with code of its own, set `Requires` or
  `After` from the editor, or build against another mod's code.
