# Optimization

What the optimization pass measured, tried, kept, and turned down, so that
work can go on from here. Started 2026-12-27.

## How it's judged

Decided with the owner (2026-12-27): the main thread's CPU time first, then
GPU time on the RTX 2070 Super, since there's no Steam Deck to measure on.
Changes nobody using the engine would notice may be tried freely, uncommitted;
anything else is asked about before it's built. Changes to Slag are brought up
on their own.

## Baseline (2026-12-27, commit 50aa715)

Packaged for shipping (NativeAOT), 1920 x 1080, headless, moving (particles:
the far view). The median of three runs' medians, in milliseconds. Linux is a
Ryzen 9 7900X with an RX 7900 XT; Windows a Core i7-9700 with an RTX 2070
Super.

| Scene | RX 7900 XT, Vulkan: CPU | GPU | 2070 Super, D3D12: CPU | GPU | 2070 Super, Vulkan: CPU | GPU |
|---|---|---|---|---|---|---|
| Crowd, 400 figures | 1.87 | 0.94 | 4.37 | 3.48 | 4.42 | 2.51 |
| Crowd, 1600 figures | 7.45 | 2.22 | 18.49 | 11.84 | 18.82 | 9.65 |
| Sponza, no lamps | 0.14 | 0.64 | 0.35 | 1.43 | 0.29 | 1.19 |
| Sponza, 64 lamps | 0.15 | 0.68 | 0.78 | 2.87 | 0.41 | 1.76 |
| Sponza, 256 lamps | 0.18 | 1.42 | 1.47 | 6.88 | 0.89 | 3.56 |
| Glass, 4000 panes | 0.79 | 0.85 | 2.29 | 0.95 | 1.57 | 1.02 |
| Forest, 8 tufts per square meter | 0.37 | 1.25 | 0.80 | 1.76 | 0.76 | 1.53 |
| Effects, 10,000 particles | 0.30 | 1.07 | 1.12 | 3.70 | 0.98 | 2.70 |

- **CPU times on Windows in Sponza, Glass, and Effects aren't to be trusted
  yet:** some differ a lot from run to run, and Sponza's grow with the lamps
  even in work the lamps don't touch (Transforms).
- **The crowd's CPU, 1600 figures, D3D12:** Render 9.4, Characters 5.0,
  Animation 2.8, Physics 0.6 (a step).
- **Physics, ms a step, Linux and Windows:** 3D's total 2.48 and 3.85, 2D's
  2.29 and 3.15. 2D's Step alone is slower on Linux: 0.75 against 0.56.
- **Hitches on D3D12:** ForestBench has frames of 13 to 16 ms in every run,
  against a usual 2, some of them inside the Foliage plugin. Vulkan has none
  as long while measuring.

## Lamps on D3D12 (done, 2026-12-27)

D3D12 took nearly twice Vulkan's GPU time with 256 lamps on the same GPU.
Timed pass by pass, all of it was in Opaque: 4.70 ms against 2.12.

| Tried | GPU, D3D12 | GPU, Vulkan | |
|---|---|---|---|
| As it was | 6.9 | 3.6 | |
| Lights, view constants, and materials copied into GPU memory | 6.9 | 3.6 | Turned down: no gain |
| `LightData` filled out from 52 to 64 bytes | 4.45 | 3.5 | **Kept** |
| And lamps out of a pixel's reach skipped | 3.9 | 3.2 | **Kept** |

A structured buffer's elements should be a multiple of 16 bytes. At 52, most
lamps straddle 16-byte blocks; that this is what costs D3D12 the time is
inferred from the gain, not seen in the driver. The other `[GpuShared]`
structs read from structured buffers already are.

On the RX 7900 XT the two took 256 lamps from 1.44 to 1.22 ms (with the
skinning change below, which Sponza doesn't use).

## Skinning on D3D12 (open)

Skinning 400 figures takes 2.56 ms on D3D12. Vulkan's 0.8 can't be set
beside it directly: its passes after Skinning are longer, so work probably
overlaps them. The whole frame's gap is about 1 ms.

| Tried | Skinning, D3D12 | |
|---|---|---|
| Weights and bones read four at a time, not one by one | 2.37 | **Kept** (RX 7900 XT: the frame's GPU 0.94 to 0.89) |
| Bone matrices copied into GPU memory | 2.17, and 0.12 for the copy | Turned down: hardly a gain |
| Slag setting push constants for compute only, not graphics too | 2.37 | Turned down: no gain |

Next to try: one dispatch for every figure instead of one each, which may
save the CPU's recording too.

## Crowd CPU (rendering done, 2026-12-27)

CPU time per frame in milliseconds, before and after:

| | CPU total | Rendering |
|---|---|---|
| 1,600 figures, Windows D3D12 | 18.5 to 12.8 | 9.4 to 3.9 |
| 1,600 figures, Windows Vulkan | 18.6 to 12.7 | 9.7 to 4.1 |
| 1,600 figures, Linux | 7.6 to 5.7 | 3.2 to 1.7 |
| 400 figures, Linux | 1.8 to 1.3 | 1.0 to 0.5 |

1. Each figure's bone matrices, which were computed one after another on the
   main thread, are computed on every core. This is most of the gain.
2. Draws are grouped by pipeline in one pass, not by a general sort; the order
   is the same.
3. An index buffer that's already bound isn't bound again.
4. Animation hands figures to its jobs in batches when there are many: 1.3 to
   1.0 ms on Linux with 1,600 figures, no real difference on Windows (2.8).

## Crowd CPU: moving the characters (done, 2026-12-27)

`CharacterController.MoveAll` (ADR 0196) works out every character's move on
every core. 1,600 figures, CPU milliseconds, before and after:

| | Characters | CPU total |
|---|---|---|
| Windows, D3D12 | 5.1 to 1.2 | 12.8 to 8.9 |
| Windows, Vulkan | 4.9 to 1.2 | 12.8 to 8.9 |
| Linux | 2.6 to 0.5 | 5.7 to 3.4 |

## Crowd CPU: animation (done, 2026-12-27)

1,600 figures, CPU milliseconds, before and after: Windows D3D12 2.89 to 1.66,
Windows Vulkan 2.82 to 1.64, Linux 1.00 to 0.49.

1. What a pose finds in the asset caches is kept until an asset changes, not
   looked up several times a frame.
2. Only the channels that move are decoded, and rotations and bone matrices
   are worked out several bones at a time.
3. The buffers poses are worked out in belong to each thread, not each pose,
   so they stay in the CPU's caches: 2.1 to 1.65 ms on Windows, 0.57 to 0.48
   on Linux.

Poses are the same to within rounding.

## Hitches on D3D12 (done, 2026-12-28)

ForestBench had a frame of 12 to 15 ms in most runs of 540, against a usual 2.
`ID3D12GraphicsCommandList::Reset` stopped for about 12 ms, at the same call
each time. Every patch of ground cover that came into range was uploaded with
a command buffer made for it and then destroyed. They're used again now, and
the longest frame in 15,400 is 4.2 ms.

That NVIDIA's driver stops because of the making and destroying is inferred
from the hitches going away, not seen in the driver.

## Still to look at

1. Particles on D3D12: Transparent takes 3.0 ms against Vulkan's 2.1.
2. The known bugs in `docs/open-items.md`.
3. 2D physics' Step on Linux, `Physics2D.Sync`, and the CPU cost of glass and
   foliage.
