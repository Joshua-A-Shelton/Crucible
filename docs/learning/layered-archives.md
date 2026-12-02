# Layered archives

How a shipped game gets updates and DLC without re-downloading
everything, and how Crucible layers archives to do it (ADR 0143).

## Why not just rebuild the archive?

A game's assets are packed into one file, Game.crpak. The simplest update
is a new Game.crpak. But stores send updates as differences between the
old and new files, in chunks (Steam's are about 1 MB). Change one texture
near the start of the archive and every asset after it moves, so most
chunks differ and players download most of the game again.

So the release's Game.crpak never changes. An update adds a second, small
archive beside it, Patch.crpak, holding only what changed. The store sees
one new file.

## Layers

At run time the archives are stacked: Game.crpak at the bottom, the patch
over it, DLC over both. When the engine asks for an asset, the newest
layer that has it answers. A patch "replaces" an asset by having a newer
copy of the same ID, and "adds" one by having an ID the release hasn't.

Assets are read on worker threads while the main thread may be mounting a
DLC. Rather than lock every read, the list of layers is never changed in
place: a change makes a new list and swaps a pointer to it in one atomic
step. A read takes whichever list was current when it started. Old lists
are kept until nothing is mounted, so no reader is ever left holding a
freed one.

## Knowing what changed

To build a patch you need to know what shipped. Mark as Release keeps the
release's Game.crpak in the project, with a record of every asset's hash
(SHA-256 of its bytes as stored). An update cooks the game as it is now,
hashes each asset, and keeps only those whose hash differs from the
record, or that are new.

Each update's patch holds everything since the release, not just since
the last update. A player who skipped an update still gets everything,
and there are never more than two layers for the game.

## Refusing what doesn't fit

Every archive has a build ID, new each cook. A patch names the build ID
of the Game.crpak it was made against. If a player somehow has a patch
for a different release, it's refused and the game runs as released,
rather than mixing assets from two builds.

DLC names the game version it was built with. A DLC made after an update
may need that update's assets, so an older game refuses it and the game
can tell the player to update.

## DLC

A DLC is listed in Build Settings like the game: its scenes and its
Always Include. Its archive holds what those reach that the game doesn't,
so shared assets (the hero, the UI) stay in the game. Whether the player
owns a DLC is the store's to say, so the game mounts it itself, once the
store agrees.

A DLC carries no code: any code it needs ships in the game's own update,
locked until the DLC is there. This is what most games do, and it works
the same whether the game runs on .NET's JIT or is compiled ahead with
NativeAOT, which can't load new code.
