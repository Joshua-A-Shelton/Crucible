# 0172 — Choosing the GPU and backend, and a software fallback

**Status:** Accepted (2026-12-14), the owner's choices; names settled as
drafted (docs/naming.md). The open item set before the vertical slice
(2026-12-12).

## Context

`render::initialize` created a Slag instance on the launcher's `--backend`
(else the platform's default) and initialized the first GPU it listed,
software GPUs filtered out. Nothing else chose: a machine whose first GPU
couldn't start, or whose backend lacked a baseline feature (older AMD
cards' Vulkan drivers lack `VK_EXT_descriptor_heap`), printed "the renderer
could not start" to stderr and exited, which a player double-clicking a
game never sees.

## Decision

Decided with the owner (2026-12-14):

1. **Launcher options only** (G-D1 a): `--backend` and a new
   `--gpu <name or vendor:device>`. The engine keeps no graphics setting
   of its own. A game keeps its player's choice with its own settings and
   applies it with **`Graphics.Restart(context, GraphicsChoice)`**, which
   quits and has the launcher start the executable again with the
   arguments it was given, `--backend` and `--gpu` replaced.
2. **A GPU is remembered by vendor and device ID** (G-D2 b), shown as
   `10de:1f07`, with its name for display; `--gpu` takes either. The LUID
   changes every boot, an index whenever GPUs change.
3. **The full fallback chain** (G-D3 a): the GPU asked for; that
   backend's first; the other backend's first; a software GPU (WARP on
   Windows; Linux has none meeting the baseline); else an error box (SDL's,
   not shown headless). A fallback is never saved.
4. **Shown through C#, not by the engine** (G-D4 b): `Graphics.Device`,
   `Graphics.Devices`, `Graphics.Fallback`, `Graphics.IsSoftware`. The
   editor shows a fallback or software GPU in its status bar.
5. **Applied at the next start** (G-D5 a): no live device change, which
   would mean rebuilding every GPU resource.
6. **No project backend preference** (G-D6 a) and **no power preference**
   (G-D7 a): picking the integrated GPU does what `LowPower` would.
7. **Tests on WARP in hosted CI** (G-D8 a), see below.

## How it works

- `render::initialize(GpuRequest, PresentPreference)` is the launcher's:
  it walks the chain and records `GraphicsFallback` (`None`, `GpuMissing`,
  `GpuFailed`, `OtherBackend`, `Software`). Instances list software GPUs
  (`allowSoftwareDevices`), tried only after every hardware one.
- `render::initialize(slag::Backend, PresentPreference)` is the tests':
  that backend's first hardware GPU, else its software one, never another
  backend. So hosted Windows CI, with no GPU, runs the D3D12 GPU tests on
  WARP, and a developer's machine runs them as before.
- `CRUCIBLE_TEST_FAIL_GPUS` makes every hardware GPU fail to start, so
  tests walk the chain (to WARP on Windows, to the error on Linux), and a
  Windows machine with a GPU can rehearse hosted CI.
- Restarting: Linux `execv`s, keeping the process ID and its parent;
  Windows starts a new process inheriting the standard handles, and the
  first exits. Either happens after the engine, renderer and platform have
  shut down, so the new one finds the GPU and window free.

## Consequences

- A game's saved GPU applies only after a restart; one that wants it at
  every start compares it with `Graphics.Device` and restarts once.
- A settings menu lists only the running backend's GPUs; listing the
  other's would mean starting it.
- On Windows a restart ends the process a parent (Steam, a script) waits
  on.
- Linux has no software fallback until lavapipe supports descriptor heaps
  (open items).
- Hosted CI on WARP isn't green yet: rehearsed on a GPU machine, the GPU
  tests pass one at a time but for four real-time checks, and editor
  checks time out six at once (open items).
