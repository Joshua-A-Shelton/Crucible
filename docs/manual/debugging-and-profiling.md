# 14. Debugging and profiling

This chapter collects the tools for finding out what a game is doing:
logging, errors, drawing debug shapes, graphics validation, debuggers,
reproducible runs, and measuring latency and audio timing. It also says
plainly what doesn't exist yet.

## 14.1 Logging

`Log.Info`, `Log.Warning`, and `Log.Error` (`Crucible.Diagnostics`) write
to one stream shared with the engine's C++: printed, written to the log
file, and shown in the editor's Log panel (chapter 6, §6.7). `Console`
output from game code or libraries lands there too. In a Shipping
package, information messages are compiled out; warnings and errors
stay, in the player's log file, which is what to ask players for in a
bug report (`~/.local/share/<Game>/<Game>.log`, or
`%LOCALAPPDATA%\<Game>\<Game>.log`, with the previous run's beside it).

## 14.2 Errors

- **An exception in a game system** (in the editor's Play) is logged with
  its stack, and play goes on: one bad system doesn't end the session.
- **An exception in an editor extension's callback** is caught and logged
  as "*Extension*: *what* failed: *message*" (chapter 8, §8.1).
- **Compile errors** appear in the Log with file and line; the game keeps
  running its last good build (chapter 6, §6.2).
- **An import that fails** shows its message on the asset in the Assets
  panel.
- **A frame that fails to render** (a render step throwing) draws nothing
  that frame, rethrows from the render system, and the next frame starts
  cleanly.
- **Device lost and out of memory** come back from the renderer as
  results, never assertions.

## 14.3 Seeing what's happening

**Debug lines** are lines in world space for one frame, drawn over the
finished image in every view without a depth test, so they're never
hidden:

```csharp
using Crucible.Debug;

DebugLines.Draw(from: enemyEye, to: target, color: new Vector4(1, 0, 0, 1));   // a sight line, this frame
```

Call it each frame the line should show; lines are cleared when the next
frame begins. Building blocks that use it:

| Call | Draws |
|---|---|
| `Physics.DrawColliders(world, colour)`, `Physics2D.DrawColliders(world, colour)` | Every collider's outline |
| `Animator.DrawSkeletons(world, colour)` | Every character's bones |

In the editor, **View > Colliders** and **View > Queries** draw every
collider and each frame's physics queries (hits and misses in different
colours) without any code; plugins' overlays follow the same switches.

**Game arguments** (`--game-arg key=value`, read from
`context.GameArguments`) are the way to add debug switches: god mode, a
start level, verbose logging of one system (chapter 6, §6.7).

## 14.4 Graphics validation

Debug builds of the engine turn on the graphics API's validation (the
D3D12 debug layer, or the Vulkan validation layer, where installed; a
missing layer is warned about, not fatal). Its messages go to the log.
This catches misuse of the GPU API by the engine or by a game's render
steps. Release and shipping builds leave it off: it's slow.

## 14.5 Debuggers

- **C#:** the editor's build of game code is unoptimized, with debug
  information, and runs in the editor's own process on .NET. Attach a
  .NET debugger (Rider, Visual Studio, VS Code) to the `CrucibleEditor`
  process to set breakpoints in game code and step through it during
  Play. Hot reload loads a new assembly, so set breakpoints again after a
  reload if the debugger doesn't follow it.
- **C++:** attach a native debugger (gdb, lldb, Visual Studio) to the
  editor or a standalone run. A native module is built with the engine's
  own build type (recorded when the engine was built), so a debug editor
  builds debug modules.
- **Packages:** NativeAOT packages keep their debug information outside
  the package (`Cache/Build/Aot/Link/bin`), to symbolize crashes from
  players' machines.

## 14.6 Reproducible runs

The launcher's options make a run repeatable, which is how Crucible's own
tests run games:

| Option | Does |
|---|---|
| `--headless` | No window: frames render offscreen |
| `--frames N` | Stops after N frames |
| `--frame-rate N` with `--fixed-clock` | Frames exactly 1/N s apart in game time, however long they really take: the same simulation every run |
| `--workers N` | How many job threads (1 to rule out threading) |
| `--backend d3d12` / `vulkan` | Compare the two graphics APIs |
| `--gpu 10de:1f07` | Run on one GPU of several (§12.8) |
| `--no-pacing`, `--present-mode` | Rule out frame pacing |

A game can be driven by a test the same way the samples are: a system
that reads game arguments, plays a script of inputs over frames, checks
the world, and prints a pass or fail line for CTest to match.

## 14.7 Measuring latency

Input-to-photon latency is the number this engine cares most about
(chapter 1, §1.6). The launcher's `--latency <file>` measures it: it
feeds synthetic input about every 23 ms (not a multiple of any common
refresh rate, so inputs land at every point of a frame) and records, on
one clock, when each input was read, when its frame was submitted, when
the GPU finished it, and when it was presented. It writes a CSV
(`frame,start_ns,read_ms,submitted_ms,gpu_done_ms,present_done_ms,submit_index`)
and prints the median, 95th percentile, and maximum of each stage.
Recording uses buffers allocated up front, so measuring doesn't change
what's measured. What software can't see (the OS input stack, the
compositor, the display) needs a photodiode.

## 14.8 Audio timing

`AudioMixer.Stats` reports the voices playing, late starts (sounds that
arrived after their scheduled time), estimated dropouts, and latency;
`AudioMixer.ScheduleDelay` shows where the adaptive delay has settled
(Audio reference).

## 14.9 Not yet

- **A profiler.** There's no CPU or GPU profiler or frame-time overlay
  yet: no per-system or per-pass timings shown anywhere. The GPU
  finishing time is stamped per frame (for the latency harness) but not
  broken down by pass. An external profiler (perf, Visual Studio's,
  PIX, RenderDoc, Radeon GPU Profiler, Nsight) works on the editor or a
  package like on any native program; RenderDoc and PIX also capture
  frames for inspection.
- **Crash reports.** Nothing collects crashes from players' machines yet;
  the kept NativeAOT debug information is for when something does.
- **An in-game console** for commands and variables.
