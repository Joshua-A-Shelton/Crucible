# Mods

How players' mods change a shipped game, and how Crucible loads them and
helps people make them (ADR 0144).

## What a mod can change

A game's content is its assets, each found by an ID, and its code. A mod
changes the game the same two ways:

- **Assets.** A mod's archive is mounted over the game's, as a patch is
  (see [Layered archives](layered-archives.md)). An asset with an ID the
  game has replaces the game's; one with a new ID adds to it. Nothing in
  the game needs to know: it asks for an ID and gets the newest copy.
- **Code.** In a game run on .NET's JIT, a mod's assembly is loaded beside
  the game's, and its components, services, and systems join the game's.
  A game compiled ahead with NativeAOT has no JIT to load new code with,
  so it takes only data mods.

Replacing a whole scene is the blunt tool. A mod that changes only part
of one does it in code: `Scene.Loaded` is raised after each scene loads,
before its first frame, so a mod can add, remove, or change entities.

## Order and conflicts

Two mods may change the same asset. Someone has to decide which wins, and
the player is best placed to: the list in `Mods.json` sets the order, and
later mods win. A mod can say it needs another (`Requires`) or must come
after one (`After`); those are honoured before the player's order. Two
mods each insisting on coming after the other can't both be satisfied,
so both stay out.

A conflict isn't an error. Mods are often built to override each other.
The log says which mod's copy was used.

## Refusing what doesn't fit

A mod is built against one version of a game. Loading it into the wrong
game, or one whose code has changed under it, would fail in confusing
ways, so the loader refuses early and says why: another game; a newer
game version than this one; another major version (the game's API may
have changed); another Crucible; code in a NativeAOT game; a mod it needs
that isn't loaded. The reason is in the log and in `ModInfo.Problem`,
for a game's mod menu to show.

## A mod kit, not the game's sources

To make a mod you need the game's assets to look at and its code to
build against, but a studio rarely wants to hand out its source files. A
mod kit is the shipped game's view instead: its assets cooked, with a
catalog saying what each one is and where it sits, and its assemblies.

A mod project is made with a kit. The editor shows the game's assets
under `Game:`, read-only. Its code is loaded as compiled plugins, the
same way any plugin built elsewhere is, so a mod's code can use the
game's types and Play runs the game's systems.

## Replacing an asset

Because an asset is found by its ID, replacing one means making an asset
with the same ID. Replace in Mod does that: a scene or prefab is text
that holds its own ID, so it's copied as it is and then edited. A texture
or model is cooked in the kit, its source left behind, so the modder
picks a new source file and its sidecar is given the game's asset's ID,
with its sub-assets' IDs by name, so references to a model's clips still
find them.

Build Mod then packs only what the mod brings: its own assets and the
ones it replaces, never the rest of the game.
