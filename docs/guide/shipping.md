# Shipping

## Trying it as a player would

**Run Standalone** runs the game in its own process on the project as it
is, with no build needed, starting from the open scene. Its output goes to
the Log ([Running standalone](../learning/running-standalone.md)).

## Build Settings

**Build > Build Settings…** opens the panel that sets what a build is:

| Setting | What it is |
|---|---|
| **Scenes** | The scenes a build includes. The first starts the game. |
| **Include** | Assets your code loads by ID that no scene uses |
| **Runtime** | **JIT** (the default; allows mods) or **NativeAOT** (one executable, no mods) |
| **Configuration** | **Shipping** compiles the engine's information messages out. **Development** keeps every message. |
| **Platforms** | Which operating systems to build for (below) |
| **Version** | The game's version, `1.0.0` by default, written into every archive |
| **Icon** | The executable's icon |
| **Patch From** | A kept release to build an update against (below) |

Then **Build > Build**.

## What a build makes

`Build/<Platform>/<Runtime>[-Development]/` holds a folder that needs
nothing installed:
- an executable named after the game;
- `Data/`, with the game's assemblies, the .NET runtime and `Game.crpak`.

Cooking follows references from the scenes and the include list, so
assets nothing uses stay out ([Cooking](../learning/cooking.md), [Shipping
a game](../learning/shipping-a-game.md)).

A packaged game writes its log, saves and input bindings to the player's
data folder. A clean Shipping run writes no log file.

## The other operating system

A package must be built on its own OS. Instead of cross-compiling, the
editor builds the other platform's package on another machine over
`ssh`: set its **Host** and where Crucible is there (**Crucible There**)
in Build Settings. Only changed files are sent. Both machines must have
the same engine sources ([Remote builds](../learning/remote-builds.md)).

## Updates and DLC

Stores send updates as differences. Rebuilding the whole archive would
move every asset, so players would download most of the game again.
Instead:

1. When you ship, **Build > Mark as Release** keeps that build's
   `Game.crpak` in the project's `Releases/<Version>/`. Commit it, with
   Git LFS suggested, so any machine can build updates.
2. For an update, set **Patch From** to that release and raise the
   **Version**. The build ships the release's archive unchanged, plus a
   `Patch.crpak` of only what changed.
3. **DLC** archives sit in `Data/DLC/`. The game mounts them with
   `MountDlc(name)`.

See [Layered archives](../learning/layered-archives.md).

## Mods

JIT games can be modded:
- **Assets:** a mod's archive is mounted over the game's, so its assets
  replace or add to the game's.
- **Code:** a mod's code loads like a plugin.
- **Mod Kit:** **Build > Build Mod Kit** makes what modders get instead
  of your sources: the game's cooked assets, a catalog of them, and its
  assemblies.
- **Mod projects:** **File > New Mod Project…** starts one from a kit.
  - The game's assets show under `Game:`, read-only.
  - **Replace in Mod** makes a mod asset with the same ID as a game asset,
    which replaces it.
  - **Build > Build Mod** builds the mod.

See [Mods](../learning/mods.md).

## Stores

Games call Crucible's own store API, such as
`Achievements.Unlock("ACH_WIN")`, and whichever store is installed does
the work. With none, as in the editor, the calls do nothing. The
**Steam** official plugin provides Steam:
- Build Settings takes its **App ID** and where the **Steamworks SDK** is;
- it can write Steam Input's action file from your input asset.

See [Stores](../learning/stores.md).
