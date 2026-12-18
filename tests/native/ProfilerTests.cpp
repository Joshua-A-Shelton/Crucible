// The profiler's core (ADR 0180): names, scopes recorded only while
// recording, nesting, jobs named after the scope that queued them, the GPU's
// tracks, and events dropped when nothing takes them.

#include <crucible/Jobs.h>
#include <crucible/Profiler.h>

#include <doctest/doctest.h>

#include <chrono>
#include <string>
#include <thread>
#include <vector>

using namespace crucible;

namespace {

struct Taken
{
    uint64_t begin;
    uint64_t end;
    std::string name;
    std::string thread;
    uint32_t depth;
};

std::vector<Taken> takeAll()
{
    std::vector<Taken> taken;
    std::vector<uint64_t> values(3 * 1024);
    uint32_t count;
    do
    {
        count = profiler::takeEvents(values);
        for (uint32_t i = 0; i + 2 < count; i += 3)
        {
            const uint64_t packed = values[i + 2];
            taken.push_back({values[i], values[i + 1], std::string(profiler::nameText(static_cast<uint32_t>(packed))),
                             std::string(profiler::threadName(static_cast<uint32_t>((packed >> 32) & 0xFFFF))),
                             static_cast<uint32_t>(packed >> 48)});
        }
    } while (count >= values.size() - 2);
    return taken;
}

// Records for the test's length.
struct Recording
{
    Recording()
    {
        profiler::setRecording(true);
    }
    ~Recording()
    {
        profiler::setRecording(false);
    }
};

void busy(void*, uint32_t, uint32_t)
{
    std::this_thread::sleep_for(std::chrono::microseconds(200));
}

} // namespace

TEST_CASE("Profiler names are the same for the same text")
{
    const uint32_t a = profiler::nameId("Profiler test: a");
    CHECK(a != 0);
    CHECK(profiler::nameId("Profiler test: a") == a);
    CHECK(profiler::nameId("Profiler test: b") != a);
    CHECK(profiler::nameText(a) == "Profiler test: a");
    CHECK(profiler::nameText(0).empty());
    // Enough names to grow the table, each still found.
    std::vector<uint32_t> ids;
    for (int i = 0; i < 1000; ++i)
    {
        ids.push_back(profiler::nameId("Profiler test: " + std::to_string(i)));
    }
    for (int i = 0; i < 1000; ++i)
    {
        CHECK(profiler::nameId("Profiler test: " + std::to_string(i)) == ids[i]);
    }
}

TEST_CASE("Profiler scopes are recorded only while recording and nest")
{
    {
        CRUCIBLE_PROFILE_SCOPE("Profiler test: unrecorded");
    }
    {
        Recording recording;
        CHECK(takeAll().empty()); // starting forgot the scope before it
        {
            CRUCIBLE_PROFILE_SCOPE("Profiler test: outer");
            {
                CRUCIBLE_PROFILE_SCOPE("Profiler test: inner");
                std::this_thread::sleep_for(std::chrono::milliseconds(1));
            }
        }
        std::vector<Taken> taken = takeAll();
        REQUIRE(taken.size() == 2);
        // In the order they ended: the inner one first.
        CHECK(taken[0].name == "Profiler test: inner");
        CHECK(taken[0].depth == 1);
        CHECK(taken[1].name == "Profiler test: outer");
        CHECK(taken[1].depth == 0);
        CHECK(taken[1].begin <= taken[0].begin);
        CHECK(taken[0].end <= taken[1].end);
        CHECK(taken[0].end - taken[0].begin >= 1'000'000);
        CHECK(taken[0].thread == taken[1].thread);
        CHECK(takeAll().empty());
    }
    // Open when recording started: not recorded from the middle.
    profiler::begin(profiler::nameId("Profiler test: open across the start"));
    {
        Recording recording;
        profiler::end();
        CHECK(takeAll().empty());
    }
}

TEST_CASE("Profiler frames mark the main thread")
{
    Recording recording;
    profiler::markFrame();
    profiler::markFrame();
    uint64_t frames[8] = {};
    REQUIRE(profiler::takeFrames(frames) == 2);
    CHECK(frames[0] <= frames[1]);
    CHECK(profiler::takeFrames(frames) == 0);
    {
        CRUCIBLE_PROFILE_SCOPE("Profiler test: on the main thread");
    }
    std::vector<Taken> taken = takeAll();
    REQUIRE(taken.size() == 1);
    CHECK(taken[0].thread == "Main");
}

TEST_CASE("Profiler jobs are named after the scope that queued them")
{
    REQUIRE(static_cast<bool>(jobs::initialize(3)));
    {
        Recording recording;
        {
            CRUCIBLE_PROFILE_SCOPE("Profiler test: batches");
            jobs::parallelFor(64, 1, busy, nullptr);
        }
        std::vector<Taken> taken = takeAll();
        int onWorkers = 0;
        for (const Taken& event : taken)
        {
            if (event.thread.rfind("Worker", 0) == 0)
            {
                CHECK(event.name == "Profiler test: batches");
                CHECK(event.depth == 0);
                ++onWorkers;
            }
        }
        CHECK(onWorkers > 0);
    }
    jobs::shutdown();
}

TEST_CASE("Profiler GPU passes have tracks of their own")
{
    Recording recording;
    const uint64_t now = profiler::now();
    profiler::addGpuPass(profiler::nameId("Profiler test: shadows"), 0, now, now + 1000);
    profiler::addGpuPass(profiler::nameId("Profiler test: culling"), 1, now, now + 500);
    profiler::addGpuPass(profiler::nameId("Profiler test: copy"), 2, now, now + 10); // not a timed queue
    std::vector<Taken> taken = takeAll();
    REQUIRE(taken.size() == 2);
    for (const Taken& event : taken)
    {
        if (event.name == "Profiler test: shadows")
        {
            CHECK(event.thread == "GPU graphics");
            CHECK(event.end - event.begin == 1000);
        }
        else
        {
            CHECK(event.name == "Profiler test: culling");
            CHECK(event.thread == "GPU compute");
        }
    }
}

TEST_CASE("Profiler events nobody takes are dropped and counted")
{
    Recording recording;
    const uint32_t name = profiler::nameId("Profiler test: flood");
    for (int i = 0; i < 40000; ++i)
    {
        profiler::Scope scope(name);
    }
    CHECK(profiler::droppedEvents() == 40000 - 32768);
    CHECK(takeAll().size() == 32768);
    profiler::setRecording(false);
    profiler::setRecording(true);
    CHECK(profiler::droppedEvents() == 0);
}
