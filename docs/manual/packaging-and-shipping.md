# 12. Packaging and shipping

This chapter covers turning a project into a game players run: what a
package is, the choices Build Settings offers, building for both
platforms, versions, updates and DLC, and stores. Chapter 5 (§5.5)
covers how assets are cooked into archives; chapter 4 (§4.4) where saves
go.

## 12.1 What Build does

**Build > Build** (or the editor's `--build <folder>` without a window,
for build machines) does everything at once:

1. builds the game's code (and its native module) for shipping;
2. **cooks** the assets reachable from the build settings' scenes and
   include list into `Game.crpak`;
3. **packages** it all into a folder in the project's `Build/`.

The result is a folder a player can run with **nothing installed**: no
.NET, no runtime libraries. Zip it, or upload it to a store.

## 12.2 The two runtimes

Build Settings' **Runtime** chooses how the game's C# runs:

| | JIT (the default) | NativeAOT |
|---|---|---|
| What ships | The launcher, the engine's core library, and `Data/` with the game's and engine's assemblies, the .NET runtime (self-contained), the game's native module, and `Game.crpak` | **One executable** holding the launcher, core, engine, game, and its C++; beside it only `Data/Game.crpak` |
| Start-up | Fast with **ReadyToRun** (the assemblies precompiled, on by default); the JIT tiers code up while playing | Fastest: everything is machine code already |
| Mods with code | Yes | No: there's no JIT to load new code. Data mods still work |
| Folder | `Build/<Platform>/JIT` | `Build/<Platform>/AOT` |

Both are real shipping options. NativeAOT is why engine and game code
must be trim- and AOT-safe (chapter 1, §1.5): the analyzers make anything
that isn't an error at compile time, rather than a crash in a shipped
game. NativeAOT's debug information (`<Game>.debug` on Linux, `<Game>.pdb`
on Windows) stays out of the package, in `Cache/Build/Aot/Link/bin`, so
crash reports can be read later (§14.9).

**The executable is named after the game** (`Walker`, `Walker.exe`) and
finds its files by that name: beside `Data/`, `Walker` runs
`Data/Walker.dll` and loads `Data/Walker.Core` if it's there. There's no
launch file to get wrong. On Windows the D3D12 Agility SDK's
`D3D12/D3D12Core.dll` sits beside the executable, where D3D12 requires
it.

**On macOS a package is an app bundle**, `Walker.app`, named after the
project as it's typed (`My Game!.app`; only `/` and `:` are replaced),
which is what Finder, Launchpad and the Dock show. Inside, the executable
is in `Contents/MacOS`, with the name it has on the other platforms, and
everything else listed above is in `Contents/Resources`, `Data/` among it.
They're apart because macOS takes every file in `Contents/MacOS` for code
that must be signed, which an archive or a settings file can't be in a way
that survives copying; the executable looks in `Contents/Resources` when
it's in a bundle. `Contents/Info.plist` gives the bundle its identifier,
name, version and icon (`Contents/Resources/AppIcon.icns`).
NativeAOT's debug information is `<Game>.dSYM`, in the Cache like the
others. Steam Input's upload folder (§12.7) sits beside the bundle, not
in it.

The bundle is **signed ad hoc** as Build's last step (Xcode's command
line tools provide `codesign`): each library in it, then the bundle,
which signs its executable and seals the rest. Apple silicon runs nothing unsigned.
An ad-hoc signature is enough on the Mac that built it. Another Mac
refuses a bundle downloaded from the internet until its player allows
it (System Settings > Privacy & Security > Open Anyway). Signing with a
Developer ID and Apple's notarization, which a game sold to players
needs, aren't built yet (ADR 0181). Don't change anything inside a
signed bundle: that breaks the signature, and macOS then refuses to open
it.

## 12.3 Shipping and Development packages

Build Settings' **Configuration**:

- **Shipping** (the default): built from the engine's shipping build, with
  information messages compiled out of the engine and game (warnings and
  errors stay). What players get.
- **Development**: every message kept. For testers and for chasing a
  problem in a real package. Goes to `JIT-Development` or
  `AOT-Development`, so all four kinds can sit side by side.

Shipping packages need the engine's shipping build (`cmake --preset
shipping`); Build says how to make it if it's missing.

## 12.4 Other platforms

A package is built for one platform at a time, because it needs that
platform's launcher and C++ compiler (and, for macOS, Apple's shader
compiler). To build the others' from one machine, tick them in Build
Settings' **Platforms** (Linux, Windows, MacOS). Each other platform
ticked gets a card under it, **Windows Machine**, **MacOS Machine** or
**Linux Machine**, naming a machine of that platform:

- an SSH host, as your OpenSSH config knows it (a Mac needs Remote Login
  turned on in its Sharing settings);
- `wsl`, for WSL on this Windows PC (so any Windows PC can build Linux
  packages);
- with the Crucible editor there, and a folder for projects.

The machines are the editor's settings, not the project's, so each
person sets their own. Build makes this machine's package here and each
other one on its machine, one after another: it sends the project there
(only what changed since last time, by content hash, as a `tar` stream;
never `Cache/` or `Build/`), runs Build there **without a GPU**, and
brings the package back. Its output joins the Log, marked with the
host. Every machine must have **the same Crucible build**: a hash of
the engine's sources made at every engine build, checked before
anything is sent. A card's **Check Connection** tests it all, and that
the machine is of the card's platform.

A Linux package copied to Windows loses its files' executable bits:
ship Linux packages from Linux, or set the bits in the store's upload
tool.

## 12.5 The game's identity

| Setting | Does |
|---|---|
| Name | The project's name: the executable's, the window's title, the player data folder's |
| **Icon** | An image of the project (square, 256 px or more is best, 1024 px for a Mac's largest): the executable's icon and its windows', the app bundle's on macOS. None: Crucible's |
| **Bundle Identifier** | macOS only, shown while MacOS is a platform: the app's reverse-DNS identity (`com.studio.mygame`), which macOS keys its preferences and permissions to. Letters, digits, `-` and `.`. Empty: `com.example.<Executable>`, enough for ad-hoc signing; Developer ID needs the game's own |
| **Version** | major.minor.patch, written into its archives: releases are kept under it, DLC requires at least it, mods name it |
| Scenes, Always Include | What's cooked (chapter 5, §5.5); the first scene is the start |

The **player data folder** is `~/.local/share/<Game>/` on Linux (or
`$XDG_DATA_HOME`), `%LOCALAPPDATA%\<Game>\` on Windows, and
`~/Library/Application Support/<Game>/` on macOS. It holds the
log (`<Game>.log` and the run before's), saves (`Saves/`), input
bindings (`Input.json`), and mods (`Mods/`, `Mods.json`).

## 12.6 Releases, updates, and DLC

**Mark as Release** (Build Settings' Release card) keeps the last full
build's `Game.crpak` exactly as shipped, in `Releases/<Version>/`, with
a record of every asset's checksum. Keep `Releases/` in version control
(with Git LFS), so any machine can build an update against it.

An **update**: set **Patch From** to a kept release and a newer version,
and Build copies that release's `Game.crpak` into the package unchanged
and writes `Patch.crpak`: every asset whose bytes differ from the
release's, or that's new. Each update's patch holds everything since the
release, so a player who skipped an update loses nothing, and there are
only ever two layers. A store's delta patching then downloads little,
since `Game.crpak` never changes. A patch is only used over the exact
release it was built against; otherwise it's refused (logged) and the
game runs as released.

**DLC**: the DLC card lists each DLC's name, scenes, and Always Include.
Each cooks into `Data/DLC/<Name>.crpak`, holding what its roots reach that
the game's don't (the game's archive leaves out what only DLC reaches).
The game mounts it when it chooses:

```csharp
foreach (string name in GameArchives.AvailableDlc)
{
    MountResult result = GameArchives.MountDlc(name);   // refused if missing, damaged, or needing a newer game
}
```

DLC is assets only; code a DLC needs ships in the game's own update, so
JIT and NativeAOT games work the same way.

## 12.7 Stores

Store features are **store-neutral** in the engine (`Crucible.Store`), so
game code doesn't change between stores, and works in the editor:

```csharp
using Crucible.Store;

Achievements.Unlock("FirstBlood");
Achievements.ShowProgress("Collector", current: 12, max: 50);
Stats.SetInt("Deaths", Stats.GetInt("Deaths") + 1);
Stats.Save();
Presence.Set("steam_display", "#InDungeon");
Overlay.Changed += open => paused = open;          // pause while the store's overlay is up
TextureHandle glyph = InputGlyphs.For(jumpAction); // the store's picture of the button
```

Without a store (the editor's Play, a game outside Steam), these are
quiet: achievements and stats are kept in memory, and unlocks are logged,
so you can see them fire. `Store.IsAvailable` says whether a real store
is running.

**Steam** is an official plugin. With it and a Steam app ID in Build
Settings:

- Build needs the **Steamworks SDK** (your own copy; its folder is set in
  the same card, per machine; nothing of Valve's is in Crucible). The
  package gets Steam's library beside the executable, and with input
  actions, Steam Input's actions file to upload.
- Shipping packages restart through Steam when launched outside it;
  Development packages get `steam_appid.txt`, so they run directly.
- Each frame the plugin takes Steam's callbacks and reads Steam Input
  (chapter 9, §9.8). Text fields focused with a gamepad open Steam's
  on-screen keyboard (on Steam Deck and in Big Picture).
- **Cloud saves** need no code: set up Steam Auto-Cloud on the Steamworks
  site to sync the player data folder's `Saves/`.
- If Steam isn't running or its library won't load, the game runs
  without a store, saying why in the log.

A different store is a `StoreBackend` subclass (every member does nothing
by default, so implement what the store has), installed with
`Store.Install`.

## 12.8 Players' GPUs

A game starts on the platform's backend (Direct3D 12 on Windows, Vulkan
on Linux, Metal on macOS) and the GPU Slag prefers (a discrete one before an integrated
one). The launcher's options change that for one run:

- `--backend d3d12` or `--backend vulkan` (`--backend metal` on macOS,
  which has no other);
- `--gpu` with a GPU's name as its driver gives it, or its ID: the PCI
  vendor and device in hexadecimal, `10de:1f07`. The ID stays the same
  across restarts and driver updates; two identical cards share one, and
  the first is taken.

A Steam player can set them as launch options.

**When the choice can't start,** the launcher tries the next of these,
and so on, so a game starts on what the machine has rather than failing:

1. the GPU asked for, on the backend asked for;
2. that backend's first GPU (the one asked for wasn't there, or didn't
   start);
3. the other backend's first GPU, which covers older AMD cards on
   Windows, whose Vulkan drivers lack what Slag needs;
4. a software GPU: WARP, through Direct3D 12, on Windows. It draws
   correctly but slowly, a few frames a second for a real scene. Linux
   has none yet: no software Vulkan driver has the descriptor heaps Slag
   needs;
5. failing, with an error box saying no graphics card could start.

Nothing is remembered: the next start tries the choice again.

**What a game sees.** `Crucible.Render.Graphics` says what's running:

```csharp
if (Graphics.Device is { } gpu)                   // null without a renderer
{
    Log.Info($"{gpu.Name} ({gpu.Id}) on {gpu.Backend}, {gpu.Type}");
}
if (Graphics.IsSoftware)
{
    ShowNotice("No graphics card could start: running on software rendering, slowly.");   // your own UI
}
// Graphics.Fallback says why it isn't what was asked for:
// None, GpuMissing, GpuFailed, OtherBackend, Software.
```

The engine shows players nothing itself; the game decides how to tell
them. In the editor, a fallback or software GPU shows in the status bar,
before the project's name.

**A settings menu** lists `Graphics.Devices`, the GPUs the running
backend has, and applies a choice by restarting:

```csharp
Graphics.Restart(context, new GraphicsChoice
{
    Backend = GraphicsBackend.Vulkan,   // null keeps the one running
    Gpu = chosen.Id,                    // null for the backend's first
});
```

`Restart` quits, and once everything has shut down, the launcher starts
the game again with the arguments it was given, `--backend` and `--gpu`
replaced. On Linux the new game replaces the old process, keeping its
process ID; on Windows it's a new process, so a launcher waiting on the
first sees it exit. Listing the other backend's GPUs would mean starting
it, so a menu offers the backend and the running backend's GPUs.

The engine keeps no setting for it: save the choice with the game's
own settings (save games, §4.4). Because the launcher picks the GPU before the
game's code runs, a saved choice applies when the game restarts on it.
To apply it at every start, compare it with `Graphics.Device` at start
and restart once when they differ.

