# Audio components

Sound in the world: sources and the listener. The calls that play sounds
from code (one-shots, buses, snapshots, music) are described here too,
since the components are only half of audio.

## How audio works

Audio is a **contract** (`crucible/Audio.h`): the components, one system,
and a set of calls, which any audio implementation honours. Crucible's
own **mixer** is the default; a game licensed for FMOD or Wwise can put
one of those behind the same contract from a native module, and its
scenes and code don't change. Until a device opens (or in headless
tests), a **null audio** stands in: silence that counts what it was
asked to do, so tests can check it.

The system `Audio.Update` (in `LateUpdate`, while the game plays) hands
the mixer every source's and the listener's position in **one batch**,
and starts the sources that play on start. The mixer then runs on its
own audio thread.

Crucible's mixer mixes in stereo at 48 kHz, up to **128 voices** on
**16 buses**. Bus 0 is the master, which every other bus feeds; bus 1
plays music; bus 15 is a shared reverb fed by the other buses' reverb
sends. The buses between are the game's to use (sound effects, voice,
ambience), and each can have effects: a low-pass filter, a reverb send,
and **ducking** (lowered while another bus plays: music ducked under
dialogue).

## Timing: why sounds are scheduled

Each one-shot is given **when** it should start, as a timestamp on the
input clock, not "now". Input events are timestamped when they happen,
up to a frame before the game sees them; animation events and hitbox
hits are timestamped where in the frame they happened. The mixer plays
each sound a small fixed **schedule delay** after its timestamp, so every
sound is late by the same amount and **rhythm is exact**: footsteps,
rapid fire, and music-synced hits keep their spacing whatever the frame
rate does. The delay adapts by default: the mixer measures how late
sounds arrive and keeps the delay just above the worst of the last two
seconds (raised at once, eased down slowly, between 5 and 100 ms,
starting at 50). `AudioMixer.Now` (0) skips the delay for sounds where
response matters more than rhythm, such as a menu click.

```csharp
using Crucible.Audio;

// A footstep at the moment the animation's event happened, at the foot.
uint voice = Crucible.Audio.Api.PlayOneShot(footstepSound, events[i].Timestamp, footPosition,
                                            volume: 0.8f, bus: SfxBus);
Crucible.Audio.Api.Stop(voice, fadeSeconds: 0.1f);

// A click, now.
Crucible.Audio.Api.PlayOneShot(clickSound, AudioMixer.Now, listenerPosition, 1, AudioMixer.MasterBus);

// Buses and snapshots.
Crucible.Audio.Api.SetBusVolume(SfxBus, 0.5f, seconds: 1);
Crucible.Audio.Api.SetBusEffects(AudioMixer.MusicBus, new BusEffects { LowPassHz = 800, DuckedBy = AudioMixer.NoBus });
Crucible.Audio.Api.DefineSnapshot("Underwater", SfxBus, volume: 0.7f, new BusEffects { LowPassHz = 600, ReverbSend = 0.6f, DuckedBy = AudioMixer.NoBus });
Crucible.Audio.Api.BlendToSnapshot("Underwater", seconds: 0.5f);

// Music: crossfade to a track on the next bar.
Crucible.Audio.Api.PlayMusic(bossTheme, new MusicTransition { CrossfadeSeconds = 2, Align = MusicAlign.Bar });
```

A sound played at the listener's position is heard from everywhere (not
positioned). `AudioMixer.CreateSound(info, samples)` makes a sound from
samples generated in code, playable by its ID like an imported one.
`AudioMixer.Stats` reports voices playing, late starts, and estimated
dropouts.

## AudioSource

A sound placed on an entity: an ambient loop (a waterfall, a generator's
hum), a radio, a crackling fire. With `PlayOnStart`, it starts when the
game starts, or when the entity appears later (spawned, or a scene
loaded); with `Loop`, it repeats. For sounds the game triggers (shots,
footsteps, impacts), use one-shots instead (above).

**Spatial** sources are positioned: panned by where they are relative to
the listener, and attenuated by distance. Full volume within
`MinDistance`; past it, quieter by the `Rolloff` curve; silent past
`MaxDistance`. Panning is constant-power, so a sound passing from one
side to the other keeps its loudness:

| `Rolloff` | Falls off |
|---|---|
| `Inverse` | As real sound does: min distance ÷ distance, so halving with each doubling; silent past the max distance. The default |
| `Linear` | Evenly from full at the min distance to silent at the max; easier to control for gameplay |
| `None` | Not at all: positioned, but at full volume |

A non-spatial source is heard everywhere at its volume (music placed in
a scene, a UI hum). `Pitch` also changes speed, as a tape would.
`Occlusion` is how much is between the source and the listener, for
implementations that muffle it; Crucible's mixer doesn't use it yet.
`Bus` picks the bus it plays on (0, the master, by default).

<!-- reference: Crucible.Audio.AudioSource -->
**`Crucible.Audio.AudioSource`** · Audio · from `Crucible.Engine`

> Plays a sound, in 3D at the entity or flat.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Clip` | Clip | asset (.crsound) | — |  |
| `Volume` | Volume | float | `1` | 0 to 2 |
| `Pitch` | Pitch | float | `1` | 0.25 to 4 |
| `Loop` | Loop | bool | `false` |  |
| `PlayOnStart` | Play On Start | bool | `false` | Starts when the game starts, or when the source appears |
| `Bus` | Bus | uint | `0` |  |
| `Spatial` | Spatial | bool | `true` |  |
| `MinDistance` | Min Distance | float | `1` | 0 to 100; Meters |
| `MaxDistance` | Max Distance | float | `50` | 0 to 1000 |
| `Rolloff` | Rolloff | enum: Linear, Inverse, None | `Inverse` |  |
| `Occlusion` | Occlusion | float | `0` | 0 to 1; How much is in the way: 0 none, 1 all; a backend may use it |
<!-- /reference -->

## AudioListener

Where the game is heard from: put it on the camera (or the player's head
in a third-person game, so sounds pan by the character rather than the
camera). Its position and facing are used; one per world. It's a tag,
with no settings.

<!-- reference: Crucible.Audio.AudioListener -->
**`Crucible.Audio.AudioListener`** · Audio · from `Crucible.Engine`

> Where sounds are heard from: usually on the camera.

A tag: it has no properties; being on the entity is what it says.
<!-- /reference -->
