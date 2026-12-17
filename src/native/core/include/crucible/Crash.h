#pragma once

// Crash reports (ADR 0178): a crash in native code (a fault, abort()), or a
// C# exception nothing caught, leaves a note of what failed, where (a stack
// as module and offset), and the log's last lines: written to stderr, to the
// end of the log file, and with a folder set, to crash-<UTC time>.txt there,
// with a minidump (.dmp) beside it on Windows. The next run finds the note.
// Nothing is sent anywhere.

#include <crucible/Export.h>
#include <crucible/Expose.h>

#include <cstdint>
#include <string_view>

namespace crucible::crash {

// How many reports a folder keeps: install() removes older ones.
inline constexpr uint32_t keptReports = 5;

// Installs the handlers. The launcher calls it first, before .NET starts, so
// the runtime's own fault handlers pass on what isn't theirs. `utf8Folder`:
// where reports go, made when the first is written; empty, the note goes
// only to stderr and the log. `utf8What` names what ran, in the note (a
// game's name, "Crucible Editor"). It also looks for the last run's report
// (lastRunCrash). False if already installed. Main thread.
CRUCIBLE_EXPORT bool install(std::string_view utf8Folder, std::string_view utf8What);

// The folder reports go to; empty when there is none.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE std::string_view folder();

// The note of the run before this one, if it crashed and wrote one; empty
// otherwise. Told once: the next run doesn't find it again.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE std::string_view lastRunCrash();

// A C# exception nothing caught, reported with its text (ADR 0178). The
// runtime ends the process afterwards; the native handler, seeing it was
// reported, doesn't report the abort that follows.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL void reportManaged(std::string_view text);

// A fault in native code that NativeAOT on Windows turned into a C#
// exception (a NullReferenceException for a null pointer), since its compiled
// C# shares the executable with Crucible's C++ (ADR 0178): `address` is
// where the exception came from. If it's native code (outside the
// executable's .managed section), it's reported as a crash with `text` (the
// exception), and the process ends; false otherwise, and on other platforms.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL bool reportNativeFault(uint64_t address, std::string_view text);

// For the crash checks: 0 faults (a write through a null pointer), 1
// calls abort().
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL void crashForTest(uint32_t kind);

} // namespace crucible::crash
