#include "EngineHost.h"

// Exported by the engine's C# layer, compiled with NativeAOT into a static
// library and linked into this executable (ADR 0011): no .NET runtime to
// start, and no assemblies to load.
extern "C" int crucible_engine_run(crucible::LaunchOptions options);

#if defined(_WIN32)
// NativeAOT's own (its Runtime/EHHelpers.cpp), in the runtime library linked
// here. A fault in this executable's C++ looks to it like one in the runtime,
// and by default it ends the process at once, past every crash handler; this
// makes it pass the fault on, to Crucible's (ADR 0178).
extern "C" void RhpContinueOnFatalErrors();
#endif

namespace crucible::launcher {

Result<int> runEngine(const std::filesystem::path&, const std::filesystem::path&, const LaunchOptions& options)
{
#if defined(_WIN32)
    RhpContinueOnFatalErrors();
#endif
    return crucible_engine_run(options);
}

} // namespace crucible::launcher
