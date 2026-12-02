# 0147 — Adaptive sound timing

**Status:** Accepted (2026-12-02); the review's findings, order 2: the
50 ms sound delay. Built 2026-12-02. Names drafted before building,
placeholders until the owner settles them (docs/naming.md).

## Context

Every scheduled sound starts its timestamp plus a fixed 50 ms after the
event (ADR 0028, 0082), so all sounds are equally late and rhythm is
exact. 50 ms covers a 30 fps frame and the trip to the audio thread; a
game at 144 fps waits the full 50 ms though about 9 would do. With the
device's buffer (about 11 ms), a key's sound is heard about 60 ms after
the key, where 20 to 30 ms is felt as a lag (findings, Animation and
audio).

## Options

- **Approach:** an adaptive delay, plus "now" for sounds that ask; the
  adaptive delay alone; "now" alone.
- **Which sounds start now:** only those that ask; anything triggered by
  input.
- **The fixed delay a game can set:** kept, as an override; removed.
- **Checking:** offline tests and the delay in the log; also a measured
  key-to-speaker tool.

## Decision

Decided by the owner (2026-12-02): both, only those that ask, kept as an
override, offline tests and the log.

1. **Adaptive by default.** As each timestamped sound reaches the audio
   thread, the mixer measures how far its time is behind the mixer's
   clock: the delay it needed. The delay is the largest need of the last
   two seconds (four half-second windows) plus `scheduleDelayMargin`
   (2 ms), within `minScheduleDelay` (5 ms) and `maxScheduleDelay`
   (100 ms). A larger need raises it at once, before that sound is
   scheduled, so it isn't late; otherwise it eases down by at most
   `scheduleDelayFall` (10 ms a second), so the spacing of sounds barely
   moves. It starts at `defaultScheduleDelay` (50 ms). Nothing is
   measured while paused.
2. **Now:** `audio::now` (0; C# `AudioMixer.Now`) as a one-shot's time
   starts it with the next block mixed, ignoring the delay: the least
   latency, its timing off by up to a frame. It was 0 already; now it has
   a name and is documented as the opt-in.
3. **A fixed delay:** `setScheduleDelay` (`AudioMixer.ScheduleDelay`'s
   setter) fixes it, turning adaptive off, for a game wanting a known
   value; `useAdaptiveScheduleDelay` turns adaptive back on
   (`isScheduleDelayAdaptive`; C# `AudioMixer.AdaptiveScheduleDelay`).
   `scheduleDelay` is the delay now, the mixer's.
4. **Seen:** `MixerStats::scheduleDelay` (now) and `scheduleDelayPeak` (the
   largest it was raised to); a game's run ends with a log line, "audio:
   sounds 9 ms after their events at the end (adaptive, at most 41 ms), 0
   late"; the editor's Stop logs the same for that Play ("Audio: …, at
   most N ms while playing").

## Consequences

- A fast game's sounds come about 40 ms sooner with the same exact
  rhythm; a 30 fps game's about 10 ms sooner; a hitch costs a few seconds
  of a longer delay, never a late sound.
- Walker's footstep check (ADR 0097) and the Metronome's set a fixed
  50 ms in their check modes: they measure each sound against a known
  delay.
- The checks (native, offline, exact): a 144 fps game's delay settling at
  a frame and the margin with no late starts; a 60 ms hitch raising it at
  once, its sound on time, held two seconds, then eased back; a fixed
  delay staying fixed (a 30 fps game's late sounds counted) and `now`
  starting at the next block. How it feels on a device is tried by hand,
  with the log line.
