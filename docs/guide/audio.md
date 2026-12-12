# Audio

Crucible mixes sound itself, on the audio device's own thread. Your game
talks to the mixer through a queue, so the two never wait on each other.
Every sound starts at an exact time, so rhythms stay exact
([Mixing audio](../learning/mixing-audio.md)).

## Sounds on entities

An `AudioSource` plays a sound (`clip`) from its entity:

| Field | Does |
|---|---|
| `volume`, `pitch`, `loop` | What they say |
| `playOnStart` | Starts it when the game starts, or when the source appears |
| `bus` | Which bus it goes through (below) |
| `spatial` | Panned and faded by where it is. Uses `minDistance`, `maxDistance` and `rolloff`. |

One entity, usually the camera or the player, has an `AudioListener`.
Spatial sounds are heard from it.

## Sounds from code

```csharp
using AudioApi = Crucible.Audio.Api;

uint voice = AudioApi.PlayOneShot(sound, timestamp, position, volume, AudioMixer.MasterBus);
AudioApi.Stop(voice, fadeSeconds: 0.2f);
```

The timestamp is when the sound should happen:
- **An event's timestamp,** such as an animation event or an input press,
  puts every sound at the same small delay after the moment it belongs to.
  The rhythm stays exact even when frames vary. The delay adapts, at about
  a frame plus the trip to the audio thread.
- **`AudioMixer.Now`** plays it as soon as possible: least latency, but its
  timing can be off by up to a frame. Use it where response matters more
  than rhythm.

See [Sound timing](../learning/sound-timing.md). The Walker sample's
`Footsteps.cs` plays a step on each footstep event, and the Metronome
sample keeps time.

## Buses, snapshots and music

- **Buses** group sounds: master, music, reverb and your own. Each has a
  volume (`SetBusVolume`, faded over time) and effects (`SetBusEffects`):
  - a low-pass filter;
  - a reverb send;
  - ducking under another bus, such as music dipping under dialogue.
- **Snapshots** are named sets of bus settings. Use `DefineSnapshot`, then
  `BlendToSnapshot` to move between them, such as into a muffled "paused"
  mix.
- **Music:** `PlayMusic(track, transition)` crossfades to a new track, now
  or on the playing track's next beat or bar.
- **`StopAll`** and **`PauseAll`** do what they say.

## Files

`.wav`, `.ogg` and `.flac` import into `.crsound`, encoded as an import
setting chooses:
- **PCM** for short, frequent effects such as footsteps and UI;
- **IMA ADPCM** at a quarter of the size, for longer effects;
- **Vorbis** at about a tenth, decoded ahead on background jobs, for music
  and long ambience.

See [Audio codecs](../learning/audio-codecs.md). Sounds can also be made in
code with `AudioMixer.CreateSound`.
