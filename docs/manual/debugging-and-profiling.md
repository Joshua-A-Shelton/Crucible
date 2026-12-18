# 14. Debugging and profiling

This chapter collects the tools for finding out what a game is doing:
logging, errors, drawing debug shapes, graphics validation, debuggers,
reproducible runs, measuring latency and audio timing, crash reports,
and the profiler. It also says plainly what doesn't exist yet.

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
| `--backend d3d12` / `vulkan` | Compare the two graphics APIs (Windows; `metal` is macOS's only one) |
| `--gpu 10de:1f07` | Run on one GPU of several (§12.8) |
| `--no-pacing`, `--present-mode` | Rule out frame pacing |
| `--crash-reports <folder>` | Write crash notes there (§14.9) |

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

## 14.9 Crash reports

When a game or the editor crashes, Crucible writes a crash note (ADR
0178). A crash is a fault in native code (a null pointer, an illegal
instruction), an `abort()` (running out of memory ends that way), or a
C# exception nothing caught on any thread. An exception in a game
system isn't one: it's logged and the frame goes on (§14.2).

**What a note holds.** What ran (the game's name, or "Crucible
Editor"), the engine's version and build, the UTC time, what failed
(the signal or exception, and the address it touched), the thread, the
stack, and the log's last 32 lines:

```text
Crucible crash report
Ran: Walker (Crucible 0.1.0, shipping)
When: 2026-12-17 07:26:33 UTC
What: an access violation (0xc0000005), writing 0x0
Thread: 4356
At: 0x7ffaa88b05b4 Crucible.Core.dll+0x905b4
Stack:
  #0 0x7ffaa88b05b4 Crucible.Core.dll+0x905b4
  #1 0x7ffaa89cbdc2 Crucible.Core.dll+0x1abdc2
  ...
Minidump: crash-2026-12-17-072633.dmp
Log (last lines):
  ...
```

Each frame is a module and an offset into it: the build's debug
information turns it into a function and line (`addr2line -e
<module> <offset>` on Linux, or a debugger on Windows), which is why
NativeAOT packages keep theirs outside the package (§14.5). On Windows
a minidump is written beside the note, the same name ending `.dmp`: open
it in Visual Studio or WinDbg with the build's PDBs to see every
thread's stack and variables. Linux has no minidump.

For a C# exception, the note holds the exception and its C# stack in
place of a native one. With the JIT, a native crash's stack shows C#
frames as "(generated code)". On Linux it stops at the first of them,
since the JIT's code has no unwind tables the handler can read. The
native frames, the ones a native crash needs, are all there.

**Where notes go.** The note is always printed to stderr and added to
the end of the log file. Notes are also written as files to:

| Run | Folder |
|---|---|
| A packaged game | `Crashes` in its player data folder, beside its log: `~/.local/share/<Game>/Crashes`, or `%LOCALAPPDATA%\<Game>\Crashes` |
| The editor | `Crashes` in its preferences folder |
| From the build tree | None, unless the launcher's `--crash-reports <folder>` names one (any run may) |

Each is `crash-<UTC time>.txt`, with its `.dmp`; the five newest are
kept, older ones removed when the next run starts. Nothing is sent
anywhere.

**On the next run.** The launcher logs that the last run crashed and
where its note is. `CrashReports.LastRunCrash` (in `Crucible`) gives a
game the note's path, or null if the last run didn't crash, so it can
tell the player and offer to send it. Sending is up to the game, with
the player's consent. The path is given once: the run after doesn't
find it again. `CrashReports.Folder` is where notes go (null for a run
from the build tree).

```csharp
if (CrashReports.LastRunCrash is { } note)
{
    // Show a message; with the player's consent, send File.ReadAllText(note)
    // (and the .dmp beside it on Windows) to the game's own server.
}
```

**Trying it.** `--game-arg check-crash=native` (or `abort`, or
`managed`) crashes a run a few frames in, on purpose. With
`check-crash=after-native`, the next run checks that it finds the
report. Crucible's own tests do this with `--crash-reports`.

**How it works.** The launcher installs the handlers before .NET
starts, so .NET's own fault handlers, which go in front, pass on the
faults that aren't in C# code. On Linux they're signal handlers. They
use only system calls and fixed buffers, and run on a stack of their
own on the main thread, so a stack overflow there is reported too. On
Windows a fault is handed to a thread started for the purpose. That
thread unwinds the stack and writes the minidump, however little stack
the faulting thread has left.

.NET complicates two cases on Windows:

- **A fault in native code under C# frames.** .NET would end the process
  itself, skipping Windows' crash filter. So Crucible also takes faults
  first, in code outside the Windows folder. Code inside it, the
  system's and the drivers', sometimes faults on purpose and recovers.
- **NativeAOT.** A NativeAOT game's compiled C# shares the executable
  with Crucible's C++, and NativeAOT turns a fault in that C++ into a
  `NullReferenceException`. The frame loop would log it and go on, so
  the engine checks every exception it catches. One that came from
  native code is reported as a crash. A game's own `catch` around an
  engine call can still swallow one.

A second crash while a note is being written isn't reported, and
neither is a stack overflow on a thread other than the main one on
Linux.

## 14.10 The profiler

**Window > Profiler** opens the Profiler panel. While it's open, every
frame is recorded and the last ten seconds are kept: the editor's own
frames, and in Play the game's too. Closing the panel stops recording.

The panel has four parts:

- **The toolbar.** Pause stops recording, so a frame can be looked at
  without new ones pushing it along; turning Pause off records again.
  The button beside it follows the newest frame again. The text gives
  the shown frame's time and the GPU's busy time in it, and, after a
  click on a bar, what that bar is.
- **The frame strip.** Each finished frame is a bar, the newest at the
  right, with lines at 60 and 30 frames a second. A click on one shows
  that frame below.
- **The timeline.** A track per thread: the main thread first, then the
  GPU's queues ("GPU graphics", and "GPU compute" when anything runs
  there), then the job workers by number. Each scope is a bar; a scope
  run inside another is a row below it. Faint vertical lines mark where
  frames start. The wheel zooms around the pointer, Shift and the wheel
  scroll the tracks, dragging pans, and a click selects a bar. Hovering
  shows a bar's name, length, and thread. Until it's zoomed, dragged, or
  a frame is picked, the view follows the newest finished frame.
- **The memory column.** Each subsystem's memory (the engine's C++
  allocator counts every allocation by subsystem, Slag's included under
  Render), .NET's heap, and the total, each now and at its peak since
  the panel opened.

What's recorded without any code:

| Track | Scopes |
|---|---|
| Main | Each phase of the frame, the systems in it (by their `Name`), and its sync point ("Update sync"). In Play, the game's phases and systems inside the editor's Play systems. The renderer's "Render" per view, with each render step's pass setup and "Record and submit passes" |
| Workers | Each job, named after the scope that queued it: "Record and submit passes" spread over the workers, a system's `parallelFor` under the system's name |
| GPU graphics, GPU compute | Each render graph pass, by its name, where it ran on the GPU |

Game code marks its own work with `Profiler.Scope` (`Crucible.Diagnostics`):

```csharp
using Crucible.Diagnostics;

using (Profiler.Scope("Pathfinding"))
{
    FindPaths();
}
```

The scope shows under the system that ran it. Any thread may open one,
a job's included. While nothing records, `Profiler.Scope` costs one
check; recording, a lookup of its name and two calls into the engine's
C++, tens of nanoseconds. Use it for work that takes microseconds, not
in a loop over every entity. `Profiler.IsRecording` says whether
anything is recording.

C++ code (the engine, native plugins) marks a scope with a macro, which
times the rest of the enclosing block:

```cpp
#include <crucible/Profiler.h>

void stepCrowd()
{
    CRUCIBLE_PROFILE_SCOPE("Crowd.Step");
    ...
}
```

A Shipping build compiles the profiler out: the macro is nothing,
`Profiler.Scope` does nothing, and the render graph doesn't time passes.
Development packages carry it, but have no panel yet to show it.

**How it works.** Every thread keeps its own record of scopes. Opening
one notes its name and the time; closing it, while recording, adds the
finished scope to the thread's buffer, which holds 32,768 of them. Once
a frame the panel takes every thread's buffer. A scope open when
recording starts isn't recorded, and a thread keeps 64 scopes open at
once; scopes deeper than that, and scopes that don't fit because
nothing took the buffer in time, are counted as lost, and the toolbar
says how many. Times come from the system's monotonic clock
(`std::chrono::steady_clock`), not the frame clock checks can fix
(§14.6).

The GPU's times come from Slag's render graph (Slag ADR 0075): each
graphics and compute pass writes a GPU timestamp at its start and end,
and each queue's last pass copies them out. When the graph reuses that
frame's slot, a couple of frames later, it converts them to the CPU's
clock through the device's timestamp calibration. So the GPU's bars
line up with the CPU's, and arrive a frame or two after them. Copy-queue
passes aren't timed. A device without timestamp calibration (some
Vulkan drivers) records no GPU times, and the graph says so in the log.

The panel keeps what it takes for ten seconds before the newest frame,
and forgets older frames and scopes once a second.

**Limits.**

- Only the editor shows it. A Development package records nothing,
  since nothing opens a panel there.
- Pause stops recording; the game goes on running. There's no saving a
  capture, and no comparing two.
- Play shows next to the Game panel by default, which hides the
  Profiler's tab when Play starts. It still records while hidden. Dock
  it elsewhere to watch both.
- GPU times are per pass, not per draw.

## 14.11 Not yet

- **A profiler in packages, and saved captures.** The Profiler shows
  only in the editor (§14.10). An external profiler (perf, Visual
  Studio's, PIX, RenderDoc, Radeon GPU Profiler, Nsight) works on the
  editor or a package as on any native program; RenderDoc and PIX also
  capture frames for inspection.
- **Collecting crash reports.** Crashes are written on the player's
  machine (§14.9), not sent anywhere; a game sends them itself. There's
  no minidump on Linux.
- **An in-game console** for commands and variables.
