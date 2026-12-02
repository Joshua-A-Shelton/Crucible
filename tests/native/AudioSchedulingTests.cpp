// Sample-accurate scheduling (ADR 0028, 0082): a sound starts at its
// timestamp plus the delay, to the frame, however its command falls between
// the device's requests; late ones start at once and are counted.

#include "AudioTestSupport.h"

using namespace crucible;
using namespace crucible::audio;
using namespace crucible::audio::testing;

namespace {

// A short click: ten frames at half scale.
std::vector<int16_t> click()
{
    return steady(0.5f, 10);
}

} // namespace

TEST_CASE("A scheduled sound starts at its time plus the delay to the frame")
{
    Offline mixer;
    const TestSound sound(click());
    (void)playOneShot(sound.id, mixer.at(0.1), here, 1, masterBus);
    mixer.mixSeconds(0.3);
    CHECK(mixer.onset(0.1f) == static_cast<int64_t>(frameOf(0.1 + defaultScheduleDelay)));
}

TEST_CASE("Sounds asked for from different frames keep their spacing")
{
    Offline mixer;
    const TestSound sound(click());
    // Footsteps half a second apart, each asked for at a different point
    // between the device's requests, a little before its time.
    const double times[] = {0.2, 0.7, 1.2, 1.7};
    const uint64_t gaps[] = {frameOf(0.13), frameOf(0.5) + 77, frameOf(0.49) + 301, frameOf(0.5) - 123};
    for (int i = 0; i < 4; ++i)
    {
        mixer.mix(gaps[i]);
        (void)playOneShot(sound.id, mixer.at(times[i]), here, 1, masterBus);
    }
    mixer.mixSeconds(0.5);
    int64_t from = 0;
    for (const double time : times)
    {
        CAPTURE(time);
        const int64_t onset = mixer.onset(0.1f, static_cast<uint64_t>(from));
        CHECK(onset == static_cast<int64_t>(frameOf(time + defaultScheduleDelay)));
        from = onset + 20;
    }
    CHECK(mixerStats().lateStarts == 0);
}

TEST_CASE("A sound asked for too late starts at once and is counted")
{
    Offline mixer;
    const TestSound sound(click());
    mixer.mix(frameOf(0.1));
    (void)playOneShot(sound.id, mixer.at(0.0), here, 1, masterBus); // due at 0.05 s
    mixer.mix(frameOf(0.1));
    CHECK(mixer.onset(0.1f) == static_cast<int64_t>(frameOf(0.1)));
    CHECK(mixerStats().lateStarts == 1);
}

TEST_CASE("The delay can be changed and now means now")
{
    Offline mixer;
    const TestSound sound(click());
    setScheduleDelay(0.02f);
    CHECK(scheduleDelay() == 0.02f);
    (void)playOneShot(sound.id, mixer.at(0.1), here, 1, masterBus);
    mixer.mixSeconds(0.2);
    CHECK(mixer.onset(0.1f) == static_cast<int64_t>(frameOf(0.12)));
    (void)playOneShot(sound.id, 0, here, 1, masterBus);
    mixer.mixSeconds(0.1);
    CHECK(mixer.onset(0.1f, frameOf(0.15)) == static_cast<int64_t>(frameOf(0.2)));
}

namespace {

// A game's frames (ADR 0147): each frame's audio mixed, then a click asked
// for at the frame's start, as a sound from an event early in the frame is;
// one every `every` frames. Returns the last click's time.
double frames(Offline& mixer, const TestSound& sound, double from, double seconds, double frameSeconds, int every)
{
    double time = from;
    for (int frame = 0; time + frameSeconds <= from + seconds; ++frame)
    {
        const double start = time;
        time += frameSeconds;
        mixer.mix(frameOf(time) - mixer.frames);
        if (frame % every == 0)
        {
            (void)playOneShot(sound.id, mixer.at(start), here, 1, masterBus);
        }
    }
    return time;
}

} // namespace

TEST_CASE("The adaptive delay settles near what a fast game's sounds need and none starts late")
{
    Offline mixer;
    useAdaptiveScheduleDelay();
    CHECK(isScheduleDelayAdaptive());
    const TestSound sound(click());
    // 144 fps: each click arrives a frame after its time (6.9 ms), so the
    // delay eases from 50 ms to that and the margin, 8.9 ms.
    frames(mixer, sound, 0, 6, 1.0 / 144, 36);
    CHECK(scheduleDelay() == doctest::Approx(1.0 / 144 + scheduleDelayMargin).epsilon(0.05));
    CHECK(mixerStats().scheduleDelay == scheduleDelay());
    CHECK(mixerStats().lateStarts == 0);
}

TEST_CASE("A hitch raises the adaptive delay at once so its sound is on time and it eases back")
{
    Offline mixer;
    useAdaptiveScheduleDelay();
    const TestSound sound(click());
    double time = frames(mixer, sound, 0, 6, 1.0 / 144, 36);
    // One 60 ms frame: its click arrives 60 ms after its time.
    const double hitch = time;
    time += 0.06;
    mixer.mix(frameOf(time) - mixer.frames);
    (void)playOneShot(sound.id, mixer.at(hitch), here, 1, masterBus);
    mixer.mix(frameOf(0.1));
    time += 0.1;
    const float raised = 0.06f + scheduleDelayMargin;
    CHECK(scheduleDelay() == doctest::Approx(raised).epsilon(0.01));
    CHECK(mixerStats().scheduleDelayPeak >= scheduleDelay());
    CHECK(mixerStats().lateStarts == 0);
    CHECK(mixer.onset(0.1f, frameOf(hitch)) == static_cast<int64_t>(frameOf(hitch + scheduleDelay())));
    // Held while the hitch is among the last windows (two seconds), then eased back.
    time = frames(mixer, sound, time, 1, 1.0 / 144, 36);
    CHECK(scheduleDelay() == doctest::Approx(raised).epsilon(0.01));
    frames(mixer, sound, time, 9, 1.0 / 144, 36);
    CHECK(scheduleDelay() == doctest::Approx(1.0 / 144 + scheduleDelayMargin).epsilon(0.05));
    CHECK(mixerStats().lateStarts == 0);
}

TEST_CASE("A fixed delay stays fixed whatever arrives and now ignores it")
{
    Offline mixer; // the tests' mixer has its delay set: fixed
    CHECK_FALSE(isScheduleDelayAdaptive());
    const TestSound sound(click());
    // A 30 fps game against a fixed 20 ms: its sounds arrive late, and are counted.
    setScheduleDelay(0.02f);
    frames(mixer, sound, 0, 1, 1.0 / 30, 3);
    CHECK(scheduleDelay() == 0.02f);
    CHECK(mixerStats().lateStarts > 0);
    // Now: the next block, whatever the delay.
    const uint64_t before = mixer.frames;
    (void)playOneShot(sound.id, now, here, 1, masterBus);
    mixer.mixSeconds(0.1);
    CHECK(mixer.onset(0.1f, before) == static_cast<int64_t>(before));
    useAdaptiveScheduleDelay();
    CHECK(isScheduleDelayAdaptive());
}
