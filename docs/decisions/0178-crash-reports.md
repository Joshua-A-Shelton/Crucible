# 0178 — Crash reports

**Status:** Accepted (2026-12-17), the owner's choices; names settled
(docs/naming.md).

## Context

ADR 0011 gave the native launcher crash handling, and ADR 0030 sent
crashes to it, but none was built. The engine review listed it for
before the first game (docs/review/findings.md, Shipping). A native
fault, an `abort()`, or a C# exception on a thread nothing caught ended
a game with nothing recorded: a packaged game's log simply stopped.

## Decision

Decided with the owner (2026-12-17):

1. **A note on every platform, a minidump on Windows.** Crucible's own
   handler, no new dependency. A crash writes a note: what ran (the
   game, or "Crucible Editor"), the engine's version and build, the
   time, what failed (the signal or exception, and the address it
   touched), the thread, the stack as module and offset, and the log's
   last 32 lines. It goes to stderr, the end of the log file, and with
   a folder set, `crash-<UTC time>.txt` there. On Windows a minidump
   (DbgHelp's `MiniDumpWriteDump`, part of the OS) goes beside it as
   `.dmp`. Linux writes no minidump: that would take Breakpad or
   Crashpad, a dependency for another time.
2. **The next run can ask.** The launcher logs that the last run
   crashed and where its note is, and `CrashReports.LastRunCrash` gives
   a game the note's path (null if the last run didn't crash), so it
   can show its own message or offer to send it. Told once. The engine
   shows nothing to the player.
3. **Nothing is sent.** Reports stay on the player's machine; a game
   that wants them collected sends them itself, with the player's
   consent. Uploading is its own decision, later.
4. **The editor too.** The same handler, its reports in its preferences
   folder's Crashes, beside its scene recovery (ADR 0148).
5. **Where they go.** A packaged game: `<player data>/<Game>/Crashes`,
   beside its log (ADR 0103); the editor: its preferences folder's
   `Crashes`; a run from the build tree: nowhere but stderr, unless
   `--crash-reports <folder>` names one, which any run may. The five
   newest reports are kept (`crash::keptReports`); older ones, and
   their minidumps, are removed when the next run starts.
6. **Checked by crashing.** `--game-arg check-crash=native|abort|managed`
   crashes deliberately a few frames in (the engine adds
   `CrashChecks` for it), and `check-crash=after-<kind>` checks the next
   run finds the report. The deliberate crash is internal, not public
   API.

## How it maps

- **Installed first.** The launcher installs the handlers before .NET
  starts (`crash::install`), so the runtime's own fault handlers, put
  in front of Crucible's, pass on what isn't theirs.
- **Linux:** `sigaction` for SIGSEGV, SIGBUS, SIGILL, SIGFPE, SIGABRT
  and SIGTRAP, on an alternate stack on the main thread (so its stack
  overflowing is reported). The handler uses only system calls and
  fixed buffers: the stack from `backtrace()` (loaded at install), each
  frame's module and offset read from `/proc/self/maps` at the crash.
  When the faulting address isn't on `backtrace()`'s stack (NativeAOT's
  handler calls Crucible's from frames `backtrace()` can't get past),
  the faulting code's frame pointers are walked instead, each read
  checked against the maps. The process then ends by the signal's
  default action, as if no handler were there.
- **Windows:** an unhandled exception filter, and a vectored exception
  handler (last in line) for faults .NET would otherwise end itself: a
  fault in native code that reaches a C# frame makes .NET fail fast,
  which skips the filter. The vectored handler only takes the fatal
  codes (access violation, stack overflow, illegal instruction, …) in
  modules outside the Windows folder; the system's and drivers' code
  may fault on purpose and handle it, and generated code (no module)
  is the runtime's. `abort()`, an invalid parameter to the C runtime
  and a pure virtual call are reported too. The faulting thread hands
  the report to a thread started at install, which unwinds a copy of
  its context by the modules' unwind tables (.NET registers its
  generated code's, so the stack goes through C# frames) and writes
  the minidump, however little stack the faulting thread had left.
  Windows Error Reporting's "stopped working" box is turned off: the
  report is Crucible's, and the game has already ended.
- **C# exceptions nothing caught:** `AppDomain.UnhandledException`
  reports the exception's text and stack (`crash::reportManaged`);
  the abort that follows isn't reported again.
- **NativeAOT on Windows** turns a fault in Crucible's C++ into a C#
  exception (a `NullReferenceException` for a null pointer): the
  compiled C# shares the executable with the C++ (in its own `.managed`
  section), and NativeAOT's handler takes the fault as its own. Where
  the engine catches exceptions to go on (a system's, in the frame
  loop) or ends the run, it asks `CrashReports.ReportIfNativeFault`
  first: an exception whose first frame is outside `.managed` came from
  native code, and is reported as the crash it is. (NativeAOT places a
  write-barrier fault, C#'s, in its C# caller, so those aren't taken
  for native.) Found writing the crash checks: before, a null pointer
  in the engine's C++ in a NativeAOT game on Windows was logged as a
  system's exception, and the game went on.
- **The log's last lines** come from a ring of the last 32 messages the
  log keeps for this, read without its lock; the note is appended to
  the log file through its file handle, bypassing its buffer. Running
  out of memory (ADR 0032) now logs what failed before `abort()`, so
  the note says it.
- **Amended 2026-12-22: release NativeAOT builds on Windows** reported
  no fault in C++ at all: only the debug build, whose executable is
  linked incrementally, was tested. In a release one NativeAOT's handler
  knows the fault isn't C#'s, takes it for its runtime's own, as they
  share the executable, and ends the process (`RaiseFailFastException`,
  which skips every other handler). The launcher now calls the runtime's
  `RhpContinueOnFatalErrors`, which passes such faults on to Crucible's
  handler: they're reported as "an access violation", with their stack.
  The function is the runtime's own, undocumented:
  docs/open-items.md rechecks it.

## Consequences

- Symbolizing is by hand: a module and offset in the note with the
  build's debug information (NativeAOT packages keep theirs outside the
  package; PDBs on Windows), or the minidump in a debugger.
- On Linux with the JIT, the stack stops at the first C# frame: the
  JIT's code has no unwind tables `backtrace()` can read. The native
  frames, the ones a native crash needs, are all there.
- A game's own `catch` around an engine call, in a NativeAOT game on
  Windows, still swallows a native fault turned into an exception; only
  the engine's own catches check.
- A second thread crashing while a report is written waits for the
  process to end; a crash inside the handler itself isn't reported.
- Threads other than the main one have no alternate stack on Linux: a
  stack overflow there isn't reported (.NET's threads have their own).
- Tests: `launcher.jit.crash-*` and `launcher.aot.crash-*` (each kind
  crashed, then its report checked), and "A crash folder keeps the
  newest reports and tells the last run's once" (native).
