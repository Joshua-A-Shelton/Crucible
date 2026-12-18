# Profiling a frame

How the Profiler (ADR 0180) finds out where a frame's time goes, on the
CPU and on the GPU, and why it's built the way it is.

## Scopes, not samples

There are two ways to see where time goes. A **sampling** profiler
(perf, Visual Studio's) stops the program thousands of times a second
and notes where each thread is; over many samples, the places it's often
found are where the time goes. It needs no changes to the code, but it
sees functions, not the game's own ideas of "the physics step" or "this
system", and a single slow frame is lost among the rest.

An **instrumenting** profiler (Tracy, Unreal Insights, Unity's) times
named **scopes** the code marks: a start, an end, a name. Every frame is
recorded whole, so one slow frame can be found and opened. That's what a
game needs most: the frame that hitched, and what in it was slow. The
cost is that only marked work shows, so the engine marks what it knows
(each phase, system, job, and render pass) and leaves the rest to
`Profiler.Scope`.

## Recording without locks

Every thread records its own scopes. Opening one pushes its name and
the time onto a small stack that only that thread touches (a
thread-local array, so no lock, no allocation). Closing it pops the
stack and, while recording, writes the finished scope into the thread's
**ring buffer**: a fixed array with two counters, one the thread
advances as it writes, one the main thread advances as it reads. With
one writer and one reader, each counter has one owner, so no lock is
needed; the writer publishes a scope by storing its counter with
**release** ordering after writing the scope, and the reader loads it
with **acquire** ordering before reading, which guarantees the reader
sees the scope's contents, not half of them. A full ring drops scopes
rather than wait, and counts them: a profiler that blocks the thread
it measures changes what it measures.

Scopes on one thread nest, so they end in the reverse of the order they
began: the inner one first. Kept in the order they ended, a thread's
scopes are sorted by their end times, which lets the timeline find the
first one in view with a binary search.

## Jobs keep their parent's name

Work split into jobs runs on whichever worker takes it. A worker's track
full of anonymous jobs says little, so a job carries the name of the
innermost scope open on the thread that queued it, and runs inside a
scope of that name. "Record and submit passes" then shows on every
worker that recorded a pass, at the moment it did.

## Timing the GPU

The GPU runs behind the CPU: a frame's commands are recorded now and run
a frame or two later. So the CPU's clock can't time them. Instead, a
command buffer can ask the GPU to write its own clock, a **timestamp**,
into a query pool when it reaches that point. Slag's render graph writes
one at the start and one at the end of each pass (Slag ADR 0075), copies
them to memory the CPU can read in the queue's last pass, and reads them
once that frame has finished, when it reuses the frame's slot.

A timestamp is in the GPU's ticks, counted from whenever the GPU likes.
**Calibration** asks the driver for the GPU's clock and the CPU's at the
same moment; from that pair, any timestamp converts to the CPU's clock:

    cpu time = cpu at calibration + (timestamp - gpu at calibration) / ticks per second

The two clocks drift apart slowly, so the graph calibrates again every
64 frames. Some GPUs count in fewer than 64 bits, so their timestamps
wrap; the difference from the calibration is taken in those bits, which
works as long as the two are less than half the range apart.

With both on one clock, the GPU's bars line up under the CPU frames that
recorded them, and a pass's length is how long the GPU spent on it. That
length includes waiting for earlier work: two passes on one queue can't
both be "running" at once in the timestamps, even if the GPU overlapped
them, so a pass's bar is an upper bound on its own cost.

## Which clock

The profiler times everything with `std::chrono::steady_clock`, the
system's monotonic clock, because that's the clock Slag's calibration
converts to. The frame's own clock (`platform::timestampNow`) is SDL's,
and checks can fix it to advance a set step per frame (ADR 0105), which
would make every scope zero long.

## Recording only while looking

Recording costs a little on every scope, and memory for the history, so
it's on only while the Profiler panel is open. What's still recorded
without it is the cheap part: the thread-local push and pop, which keep
the stack right if recording starts mid-scope, and the GPU's two
timestamps a pass, so turning recording on needs no graph rebuilt. A
Shipping build compiles all of it out.
