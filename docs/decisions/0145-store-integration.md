# 0145 — Store integration

**Status:** Accepted (2026-12-01); the review's findings, order 1: store
integration. Built 2026-12-01; tried by hand with Valve's test app (480) on Linux, a
Shipping package restarting through Steam and a Development one running
under it with its overlay. Names settled by the owner 2026-12-01
(docs/naming.md).

## Context

The review found no store integration (findings, Shipping): no
achievements, cloud saves, overlay, Steam Input, or on-screen keyboard.
Steam is the store that matters first; the input layer (ADR 0141) was
built on Steam Input's model so Steam Input could feed it. The Steamworks
SDK's license (Valve's SDK Access Agreement) lets a game use the SDK and
ship its runtime library, but doesn't clearly let an open-source engine
host the SDK, so it needed the owner's decision.

## Options

- **The SDK:** the developer brings it (nothing of Valve's in Crucible);
  or fetched at configure time.
- **Bindings:** our own, small; Steamworks.NET; or Facepunch.Steamworks.
- **API:** store-neutral, Steam the first backend; or Steam-specific.
- **Scope:** achievements and stats; overlay and text input; cloud saves;
  native Steam Input.
- **Settings:** the app ID in the project, the SDK per machine; or both in
  the project.
- **Placement:** the neutral API in core, Steam an official plugin; or
  all in a plugin.
- **Started outside Steam:** restart through Steam in Shipping; or never.
- **Steam Input:** actions and glyphs; or actions only.

## Decision

Decided by the owner (2026-12-01): every first option, and all four parts
of the scope, native Steam Input among them.

1. **Store-neutral, in core** (`Crucible.Store`): `Store` (`Current`,
   `Name`, `IsAvailable`, `Install`) and what a store implements,
   `StoreBackend` (each member does nothing by default). A game calls
   `Achievements` (`Unlock`, `IsUnlocked`, `ShowProgress`, `Clear`),
   `Stats` (`GetInt`, `SetInt`, `GetFloat`, `SetFloat`, `Save`),
   `Presence` (`Set`, `Clear`), `Overlay` (`IsOpen`, `Changed`),
   `TextInput` (`IsAvailable`, `ShowKeyboard`), and `InputGlyphs.For`.
   Without a store they're quiet: achievements and stats are kept in
   memory and unlocks logged, so the editor's Play shows them.
2. **Steam, an official plugin** (`plugins/Steam`, its runtime assembly
   `Steam.dll`): `SteamSystem` (BeginFrame) starts Steam in a game run
   from its archive with a Steam app ID, installs `SteamStore`, and each
   frame takes Steam's callbacks (manual dispatch: the overlay's opening
   and closing) and reads Steam Input. The editor's Play never starts it.
3. **The developer's SDK:** Valve's `steam_api` library is called through
   its flat C API, each function looked up by name (`SteamApi`), written
   against SDK 1.65 and its interfaces' versions (`SteamUserStats_v013`,
   `SteamFriends_v018`, `SteamUtils_v011`, `SteamInput_v007`). An SDK
   missing one is refused, naming it. Nothing of Valve's is in the
   repository.
4. **Settings:** `BuildSettings.SteamAppId` (Build Settings' Steam card,
   shown for a project using the plugin), carried into
   `RuntimeSettings.SteamAppId`; this machine's SDK folder in the editor's
   settings (`EditorSettings.SteamworksSdk`), set in the same card.
5. **Build:** a game on Steam (an app ID, the plugin used) isn't built
   without the SDK. Its package gets the SDK's `steam_api64.dll` or
   `libsteam_api.so` beside the executable; a Development package also
   gets `steam_appid.txt`; with input actions, `SteamInput/` gets Steam
   Input's in-game actions file, `game_actions_<AppId>.vdf`, to upload.
6. **Outside Steam:** the game calls Steam's `RestartAppIfNecessary`,
   which starts it again through Steam unless `steam_appid.txt` is there:
   so Shipping packages restart through Steam and Development ones don't,
   as decided, with no flag of our own. Steam not running, or its library
   not loading, leaves the game running without a store, saying why.
7. **Steam Input:** the input asset's sets become action sets and its
   actions Steam's by name: Digital a button, Axis an analog trigger (0 to
   1), Vector a stick moving like a joystick, or like a mouse when the
   asset binds it to the mouse. Each frame, the controllers Steam handles
   drive the actions through the core's new `setExternalAction`, as one
   more binding (the strongest controller's value). Steam keeps one action
   set active: the game's first enabled set is it, its other enabled sets
   layers (`actionSetCount`, `actionSetName` list them). `InputGlyphs.For`
   gives Steam's picture for the action's first input on the last
   controller used, read from Steam's PNG (`PngTexture`: games have no
   image decoder).
8. **On-screen keyboard:** a text field taking focus while the last
   device was a gamepad asks the store for its keyboard; Steam shows its
   floating keyboard on Steam hardware or in Big Picture.
9. **Cloud saves:** Steam Auto-Cloud, set up on the Steamworks site, no
   code: the saves are in the player data folder's `Saves/`
   (`%LOCALAPPDATA%\<Game>\Saves` on Windows, `~/.local/share/<Game>/Saves`
   on Linux; Auto-Cloud's roots WinAppDataLocal and LinuxHome).

## Consequences

- A game reaches achievements, stats, presence, the overlay, the Deck's
  keyboard, and Steam Input the same way under any store; a second store
  is a second backend.
- Projects using every official plugin (`"*"`) ship `Steam.dll` too; it
  does nothing without an app ID.
- As built, beside the drafted names: the SDK folder is set in Build
  Settings' Steam card (the editor has no settings window); Steam Input's
  file is written by the editor's Packager (`SteamInputActions`), since
  plugins have no step in Build; `SteamSystem` and `PngTexture` were
  added while building.
- Not yet: the Cloud API (`ISteamRemoteStorage`); leaderboards; Steam
  Input's actions in the editor (they come from the input asset); an Axis
  that goes negative under Steam Input (an analog trigger reads 0 to 1);
  per-controller players.
- The checks: `InputActionTests` (native), another source driving
  actions and sets listed by name; `StoreTests` (JIT and NativeAOT), the
  quiet store and a store's calls routed, the overlay closed with its
  store; `Steam.Tests`, glyph PNGs read through each row filter, the
  in-game actions file, and, with `CRUCIBLE_STEAMWORKS_SDK` set, the
  SDK's library holding every function (Steam not started);
  `launcher.jit.store` (`StoreChecks`), the Steam card, an app ID refused
  and saved, a build refused without the SDK, then built with a stand-in
  SDK, and run without Steam. Steam itself is tried by hand with Valve's
  test app, 480 (Spacewar), on both platforms.
