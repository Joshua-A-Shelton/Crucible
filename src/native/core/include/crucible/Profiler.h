#pragma once

// The profiler (ADR 0180): named scopes timed on every thread, kept while
// something records (the editor's Profiler panel), and taken once a frame.
// C++ marks a scope with CRUCIBLE_PROFILE_SCOPE("Name"); C# with
// Profiler.Scope("Name"). A job is named after the scope that queued it, and
// the renderer adds its passes' GPU times (Slag ADR 0075) as tracks of their
// own. A Shipping build (CRUCIBLE_SHIPPING) compiles it out: the macro is
// nothing, and the functions do nothing.
//
// Times are nanoseconds on std::chrono::steady_clock, the clock Slag's GPU
// times are calibrated to; not platform::timestampNow, which checks can fix.

#include <crucible/Export.h>
#include <crucible/Expose.h>

#include <cstdint>
#include <span>
#include <string_view>

namespace crucible::profiler {

// A name's ID, the same for the same text everywhere; 0 is no name. Kept
// for the process's life. Thread-safe; it takes a lock, so look a name up
// once (the macro keeps it in a static).
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL uint32_t nameId(std::string_view name);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL std::string_view nameText(uint32_t id);

// Opens and closes a scope on the calling thread. Scopes nest; a thread
// keeps 64 open at once, deeper ones aren't recorded. Cheap while nothing
// records: a thread-local push and pop.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL void begin(uint32_t name);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL void end();

// Starts or stops recording. Starting forgets anything not yet taken.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL void setRecording(bool on);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL bool recording();

// The profiler's clock.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL uint64_t now();

// The innermost open scope's name on this thread while recording, else 0.
// The job system names queued jobs with it.
CRUCIBLE_EXPORT uint32_t currentName();

// A frame starts now: called by the frame loop on its thread, which the
// profiler then calls "Main".
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL void markFrame();

// A pass's GPU time (Slag ADR 0075), on the track of its queue (0 graphics,
// 1 compute). Any thread.
CRUCIBLE_EXPORT void addGpuPass(uint32_t name, uint32_t queue, uint64_t beginNs, uint64_t endNs);

// What finished since the last take, for the editor; main thread. Events
// are three values each: begin, end, then the name in the low 32 bits, the
// thread in the next 16, and the depth (scopes open around it) in the top
// 16. Each returns how many values it wrote; call again while it fills
// `into`. Frames are their start times.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL uint32_t takeEvents(std::span<uint64_t> into);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL uint32_t takeFrames(std::span<uint64_t> into);

// The threads that have recorded, by the index events carry: "Main",
// "Worker 3", "GPU graphics", "Thread 7".
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL uint32_t threadCount();
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL std::string_view threadName(uint32_t index);

// Events lost since recording started: a thread's buffer was full (nothing
// took them in time), or its scopes nested too deep.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL uint64_t droppedEvents();

// Times its block as a scope.
class Scope
{
public:
    explicit Scope(uint32_t name)
    {
        begin(name);
    }
    ~Scope()
    {
        end();
    }
    Scope(const Scope&) = delete;
    Scope& operator=(const Scope&) = delete;
};

} // namespace crucible::profiler

#define CRUCIBLE_PROFILE_JOIN2(a, b) a##b
#define CRUCIBLE_PROFILE_JOIN(a, b) CRUCIBLE_PROFILE_JOIN2(a, b)

// Times the rest of the enclosing block as a scope named `name` (a string
// literal, or any text that lives while the program does).
#if defined(CRUCIBLE_SHIPPING)
#define CRUCIBLE_PROFILE_SCOPE(name) static_cast<void>(0)
#else
#define CRUCIBLE_PROFILE_SCOPE(name)                                                                                   \
    static const uint32_t CRUCIBLE_PROFILE_JOIN(crucibleProfileName, __LINE__) = ::crucible::profiler::nameId(name);   \
    const ::crucible::profiler::Scope CRUCIBLE_PROFILE_JOIN(crucibleProfileScope, __LINE__)(                           \
        CRUCIBLE_PROFILE_JOIN(crucibleProfileName, __LINE__))
#endif
