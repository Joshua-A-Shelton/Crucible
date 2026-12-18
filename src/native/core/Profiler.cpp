#include <crucible/Jobs.h>
#include <crucible/Memory.h>
#include <crucible/Profiler.h>
#include <crucible/Vector.h>

#include <atomic>
#include <chrono>
#include <cstdio>
#include <cstring>
#include <mutex>

namespace crucible::profiler {

namespace {

// Each thread's finished events wait here until the main thread takes them:
// one writer (the thread), one reader (take), so a ring with two indices.
// 32768 events is far more than a frame makes; past it, events are dropped.
constexpr uint32_t ringSize = 1u << 15;
constexpr uint32_t maxDepth = 64;

struct Event
{
    uint64_t begin;
    uint64_t end;
    uint32_t name;
    uint16_t depth;
};

struct ThreadBuffer
{
    char name[24] = {};
    uint16_t index = 0;
    std::atomic<uint32_t> head{0}; // written by the thread
    std::atomic<uint32_t> tail{0}; // written by take
    Event events[ringSize];

    void push(const Event& event, std::atomic<uint64_t>& dropped)
    {
        uint32_t h = head.load(std::memory_order_relaxed);
        if (h - tail.load(std::memory_order_acquire) >= ringSize)
        {
            dropped.fetch_add(1, std::memory_order_relaxed);
            return;
        }
        events[h & (ringSize - 1)] = event;
        head.store(h + 1, std::memory_order_release);
    }
};

struct OpenScope
{
    uint32_t name;
    bool live;
    uint64_t begin;
};

struct State
{
    std::atomic<bool> recording{false};
    std::atomic<uint64_t> dropped{0};

    std::mutex threadsLock;
    Vector<ThreadBuffer*> threads{MemoryTag::General};
    uint32_t unnamedThreads = 0;

    // The GPU's tracks, one per queue, written by whichever thread renders.
    std::mutex gpuLock;
    ThreadBuffer* gpu[2] = {};

    std::mutex namesLock;
    Vector<char*> names{MemoryTag::General}; // [0] is no name
    Vector<uint32_t> nameLengths{MemoryTag::General};
    Vector<uint32_t> nameTable{MemoryTag::General}; // open addressing: ID or 0
    Vector<uint64_t> nameHashes{MemoryTag::General};

    // Main thread only (markFrame and takeFrames).
    Vector<uint64_t> frames{MemoryTag::General};
};

State& state()
{
    static State instance;
    return instance;
}

thread_local OpenScope openScopes[maxDepth];
thread_local uint32_t openDepth = 0;
thread_local ThreadBuffer* threadBuffer = nullptr;

ThreadBuffer* registerThread(const char* name)
{
    State& s = state();
    ThreadBuffer* buffer = create<ThreadBuffer>(MemoryTag::General);
    std::lock_guard lock(s.threadsLock);
    buffer->index = static_cast<uint16_t>(s.threads.size());
    if (name != nullptr)
    {
        std::snprintf(buffer->name, sizeof(buffer->name), "%s", name);
    }
    else if (int32_t worker = jobs::currentWorker(); worker >= 0)
    {
        std::snprintf(buffer->name, sizeof(buffer->name), "Worker %d", worker);
    }
    else
    {
        std::snprintf(buffer->name, sizeof(buffer->name), "Thread %u", ++s.unnamedThreads);
    }
    s.threads.pushBack(buffer);
    return buffer;
}

ThreadBuffer* thisThread()
{
    if (threadBuffer == nullptr)
    {
        threadBuffer = registerThread(nullptr);
    }
    return threadBuffer;
}

uint64_t hashOf(std::string_view text)
{
    uint64_t hash = 14695981039346656037ull; // FNV-1a
    for (char c : text)
    {
        hash = (hash ^ static_cast<uint8_t>(c)) * 1099511628211ull;
    }
    return hash;
}

// Under namesLock: the table slot holding `text`, or the empty one it goes in.
uint32_t& slotOf(State& s, std::string_view text, uint64_t hash)
{
    const size_t mask = s.nameTable.size() - 1;
    for (size_t i = hash & mask;; i = (i + 1) & mask)
    {
        uint32_t id = s.nameTable[i];
        if (id == 0 || (s.nameHashes[id] == hash && s.nameLengths[id] == text.size() &&
                        std::memcmp(s.names[id], text.data(), text.size()) == 0))
        {
            return s.nameTable[i];
        }
    }
}

void grow(State& s)
{
    size_t capacity = s.nameTable.empty() ? 256 : s.nameTable.size() * 2;
    s.nameTable.clear();
    s.nameTable.resize(capacity); // zeroed: every slot empty
    for (uint32_t id = 1; id < s.names.size(); ++id)
    {
        slotOf(s, {s.names[id], s.nameLengths[id]}, s.nameHashes[id]) = id;
    }
}

} // namespace

uint32_t nameId(std::string_view name)
{
    State& s = state();
    const uint64_t hash = hashOf(name);
    std::lock_guard lock(s.namesLock);
    if (s.names.empty())
    {
        s.names.pushBack(nullptr);
        s.nameLengths.pushBack(0);
        s.nameHashes.pushBack(0);
    }
    if ((s.names.size() + 1) * 2 > s.nameTable.size())
    {
        grow(s);
    }
    uint32_t& slot = slotOf(s, name, hash);
    if (slot == 0)
    {
        char* text = static_cast<char*>(allocate(name.size() + 1, 1, MemoryTag::General));
        std::memcpy(text, name.data(), name.size());
        text[name.size()] = '\0';
        slot = static_cast<uint32_t>(s.names.size());
        s.names.pushBack(text);
        s.nameLengths.pushBack(static_cast<uint32_t>(name.size()));
        s.nameHashes.pushBack(hash);
    }
    return slot;
}

std::string_view nameText(uint32_t id)
{
    State& s = state();
    std::lock_guard lock(s.namesLock);
    return id != 0 && id < s.names.size() ? std::string_view(s.names[id], s.nameLengths[id]) : std::string_view();
}

uint64_t now()
{
    return static_cast<uint64_t>(
        std::chrono::duration_cast<std::chrono::nanoseconds>(std::chrono::steady_clock::now().time_since_epoch())
            .count());
}

#if defined(CRUCIBLE_SHIPPING)

void begin(uint32_t) {}
void end() {}
void setRecording(bool) {}
bool recording()
{
    return false;
}
uint32_t currentName()
{
    return 0;
}
void markFrame() {}
void addGpuPass(uint32_t, uint32_t, uint64_t, uint64_t) {}

#else

void begin(uint32_t name)
{
    const uint32_t depth = openDepth++;
    if (depth < maxDepth)
    {
        const bool live = state().recording.load(std::memory_order_relaxed);
        openScopes[depth] = {name, live, live ? now() : 0};
    }
}

void end()
{
    if (openDepth == 0)
    {
        return;
    }
    const uint32_t depth = --openDepth;
    State& s = state();
    if (depth >= maxDepth)
    {
        if (s.recording.load(std::memory_order_relaxed))
        {
            s.dropped.fetch_add(1, std::memory_order_relaxed);
        }
        return;
    }
    const OpenScope& open = openScopes[depth];
    // Only a scope that began while recording, so one open across a start
    // isn't recorded from zero.
    if (open.live && s.recording.load(std::memory_order_relaxed))
    {
        thisThread()->push({open.begin, now(), open.name, static_cast<uint16_t>(depth)}, s.dropped);
    }
}

void setRecording(bool on)
{
    State& s = state();
    if (on && !s.recording.load())
    {
        std::lock_guard lock(s.threadsLock);
        for (ThreadBuffer* buffer : s.threads)
        {
            buffer->tail.store(buffer->head.load(std::memory_order_acquire), std::memory_order_release);
        }
        s.frames.clear();
        s.dropped.store(0);
    }
    s.recording.store(on);
}

bool recording()
{
    return state().recording.load(std::memory_order_relaxed);
}

uint32_t currentName()
{
    if (!state().recording.load(std::memory_order_relaxed))
    {
        return 0;
    }
    static const uint32_t job = nameId("Job");
    for (uint32_t depth = openDepth < maxDepth ? openDepth : maxDepth; depth > 0; --depth)
    {
        if (openScopes[depth - 1].live)
        {
            return openScopes[depth - 1].name;
        }
    }
    return job;
}

void markFrame()
{
    State& s = state();
    if (threadBuffer == nullptr)
    {
        threadBuffer = registerThread("Main");
    }
    else if (std::strcmp(threadBuffer->name, "Main") != 0)
    {
        std::lock_guard lock(s.threadsLock);
        std::snprintf(threadBuffer->name, sizeof(threadBuffer->name), "Main");
    }
    if (s.recording.load(std::memory_order_relaxed))
    {
        s.frames.pushBack(now());
    }
}

void addGpuPass(uint32_t name, uint32_t queue, uint64_t beginNs, uint64_t endNs)
{
    State& s = state();
    if (queue > 1 || !s.recording.load(std::memory_order_relaxed))
    {
        return;
    }
    std::lock_guard lock(s.gpuLock);
    if (s.gpu[queue] == nullptr)
    {
        s.gpu[queue] = registerThread(queue == 0 ? "GPU graphics" : "GPU compute");
    }
    s.gpu[queue]->push({beginNs, endNs, name, 0}, s.dropped);
}

#endif

uint32_t takeEvents(std::span<uint64_t> into)
{
    State& s = state();
    uint32_t written = 0;
    std::lock_guard lock(s.threadsLock);
    for (ThreadBuffer* buffer : s.threads)
    {
        uint32_t tail = buffer->tail.load(std::memory_order_relaxed);
        const uint32_t head = buffer->head.load(std::memory_order_acquire);
        for (; tail != head && written + 3 <= into.size(); ++tail)
        {
            const Event& event = buffer->events[tail & (ringSize - 1)];
            into[written++] = event.begin;
            into[written++] = event.end;
            into[written++] = event.name | (uint64_t(buffer->index) << 32) | (uint64_t(event.depth) << 48);
        }
        buffer->tail.store(tail, std::memory_order_release);
    }
    return written;
}

uint32_t takeFrames(std::span<uint64_t> into)
{
    State& s = state();
    const uint32_t count = static_cast<uint32_t>(s.frames.size() < into.size() ? s.frames.size() : into.size());
    for (uint32_t i = 0; i < count; ++i)
    {
        into[i] = s.frames[i];
    }
    const size_t left = s.frames.size() - count;
    std::memmove(s.frames.data(), s.frames.data() + count, left * sizeof(uint64_t));
    s.frames.resize(left);
    return count;
}

uint32_t threadCount()
{
    State& s = state();
    std::lock_guard lock(s.threadsLock);
    return static_cast<uint32_t>(s.threads.size());
}

std::string_view threadName(uint32_t index)
{
    State& s = state();
    std::lock_guard lock(s.threadsLock);
    return index < s.threads.size() ? std::string_view(s.threads[index]->name) : std::string_view();
}

uint64_t droppedEvents()
{
    return state().dropped.load(std::memory_order_relaxed);
}

} // namespace crucible::profiler
