# Stores

How a game talks to the store it's sold on, and how Crucible does it for
Steam (ADR 0145).

## One API, any store

Achievements, stats, rich presence, the overlay, and an on-screen keyboard
exist on every big store, under different names. If game code called
Steam directly, selling on a second store would mean changing the game.
So the game calls Crucible's own `Achievements.Unlock("ACH_WIN")`, and
whichever store is installed does the work. With none (in the editor, or
a build for a store not supported yet), the calls are quiet: unlocks are
logged and kept in memory, so Play shows what a store would be told.

## Bringing your own SDK

Valve's SDK comes with an agreement that lets a game use it and ship its
library, but not clearly lets anyone republish it. So Crucible holds
nothing of Valve's. Each developer downloads the SDK, tells the editor
where it is, and Build copies Steam's library (`steam_api64.dll`,
`libsteam_api.so`) beside their game.

To call that library from C# without Valve's headers at build time,
Crucible uses the SDK's flat C API: plain functions with fixed names. The
library is loaded when the game starts and each function looked up by
name. A function's name carries its interface's version
(`SteamAPI_SteamInput_v007`), so an SDK that changed an interface is
caught at once, with its name, instead of crashing later.

## Matching a C library's memory exactly

Calling C from C# means agreeing on how structures sit in memory. Steam
Input's action data is packed to single bytes (`#pragma pack(push, 1)`)
while its callback messages use four-byte packing on Linux and eight on
Windows. Getting this wrong doesn't fail to compile; it reads garbage.
That's why the bindings were written against the SDK's headers, and why
the SDK's library is loaded in a test whenever one is present.

## Started outside Steam

A game sold on Steam should run through Steam: that's how it knows who
owns it and can show the overlay. Steam's `RestartAppIfNecessary` starts
it again through Steam when it wasn't, unless a `steam_appid.txt` sits
beside it, which developers use while testing. So Development packages
get that file and Shipping ones don't: the store's own rule decides, no
flag of Crucible's.

## Steam Input

Steam Input lets players remap any controller in Steam's own interface,
to actions the game declares. Crucible's input actions were modeled on
Steam's (sets of named actions), so Build writes the input asset out as
Steam's actions file and, at run time, Steam's values drive the same
actions as one more binding. The game's code doesn't change: it reads
`Jump` whether a key, an SDL gamepad, or Steam Input pressed it.

Steam allows one active action set plus layers on top; Crucible lets a
game enable several. The first enabled set becomes Steam's active set and
the rest its layers.

Prompts want the right picture: the controller's own button, as the
player has it remapped. Steam gives a PNG for each input; games carry no
image decoder (importing images is the editor's job), so the Steam plugin
reads those PNGs itself.

## Cloud saves without code

Steam's Auto-Cloud syncs a folder chosen on the Steamworks website. Saves
already live in one place per player (`Saves/` in the player data
folder), so pointing Auto-Cloud there is all it takes.
