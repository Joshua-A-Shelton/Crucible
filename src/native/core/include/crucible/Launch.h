#pragma once

// What the launcher tells the engine's C# entry point (ADR 0011): parsed from
// the command line in C++, the only place it is parsed, and passed by value
// to crucible_engine_run. Names are placeholders (docs/naming.md).

#include <crucible/Export.h>
#include <crucible/Expose.h>

#include <cstdint>
#include <span>
#include <string_view>

namespace crucible {

struct CRUCIBLE_EXPOSE LaunchOptions
{
    uint32_t frameLimit; // --frames N: stop after N frames; 0 runs until quit
    bool headless;       // --headless: no window; frames render into an offscreen surface
    bool noPacing;       // --no-pacing: skip BeginFrame's pacing wait (ADR 0003 lets games opt out)
    bool editor;         // the editor launcher: the editor opens --project and --scene itself (ADR 0073)
    uint32_t frameRate;  // --frame-rate N: frames start 1/N s apart, in real time; 0 runs as fast as pacing lets
    bool fixedClock;     // --fixed-clock: the clock moves on exactly 1/frameRate s a frame, never waiting (ADR 0105)
    bool noGpu;          // --no-gpu: no renderer and no frames; the game's NoGpuEntry runs instead (ADR 0146)
};

// --latency <file>: where the latency harness writes its CSV. Strings can't
// be fields of an exposed struct (ADR 0017), so the launcher stores the path
// here and C# reads it back. Empty: the harness is off.
CRUCIBLE_EXPORT void setLatencyLogPath(std::string_view utf8Path);
// Copies as much of the UTF-8 path as fits into `buffer` and returns its
// full length; call again with a larger buffer if it didn't fit.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE uint32_t latencyLogPath(std::span<uint8_t> buffer);

// --game <file>: the game assembly the engine loads (ADR 0011's JIT path), and
// --game-arg key=value, repeatable: options for the game, which the engine
// passes on without reading them. Stored like the latency path; the strings
// are valid until the launcher changes them, which it doesn't once the
// engine runs. Empty path: no game.
CRUCIBLE_EXPORT void setGamePath(std::string_view utf8Path);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE std::string_view gamePath();
CRUCIBLE_EXPORT void addGameArgument(std::string_view utf8Argument);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE uint32_t gameArgumentCount();
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE std::string_view gameArgument(uint32_t index);

} // namespace crucible
