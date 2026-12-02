using Crucible.Assets;

namespace Crucible.Audio;

/// <summary>
/// Crucible's mixer (ADR 0082): the scheduling delay, what it's doing, and
/// sounds made in code. The contract's calls (one-shots, buses, music) are
/// <see cref="Api"/>'s and work with any audio implementation.
/// </summary>
public static class AudioMixer
{
    // As crucible/Audio.h has them.
    public const int MixRate = 48000;
    public const int MaxVoices = 128;
    public const uint MasterBus = 0;
    public const uint MusicBus = 1;
    public const uint ReverbBus = 15;
    public const uint NoBus = 0xFFFFFFFF;

    /// <summary>The schedule delay a mixer starts at, 50 ms; adaptive, it moves from there (ADR 0147).</summary>
    public const float DefaultScheduleDelay = 0.05f;

    /// <summary>
    /// A one-shot's time meaning now (ADR 0147): it starts with the next
    /// block mixed, ignoring the delay; least latency, its timing off by up
    /// to a frame. For sounds where response matters more than rhythm.
    /// </summary>
    public const ulong Now = 0;

    /// <summary>
    /// Seconds after its timestamp a scheduled sound starts, so every sound
    /// is late by the same amount. Adaptive by default (ADR 0147): about a
    /// frame and the trip to the audio thread, measured. Setting it fixes
    /// it, turning <see cref="AdaptiveScheduleDelay"/> off.
    /// </summary>
    public static float ScheduleDelay
    {
        get => Api.ScheduleDelay();
        set => Api.SetScheduleDelay(value);
    }

    /// <summary>Whether the schedule delay adapts (ADR 0147): on by default, off once <see cref="ScheduleDelay"/> is set.</summary>
    public static bool AdaptiveScheduleDelay
    {
        get => Api.IsScheduleDelayAdaptive();
        set
        {
            if (value)
            {
                Api.UseAdaptiveScheduleDelay();
            }
            else
            {
                Api.SetScheduleDelay(Api.ScheduleDelay());
            }
        }
    }

    /// <summary>Voices playing, late starts, estimated dropouts and latency.</summary>
    public static MixerStats Stats => Api.MixerStats();

    /// <summary>
    /// A sound made in code: <paramref name="samples"/> interleaved by
    /// channel, playable by its ID like an imported one.
    /// </summary>
    public static AssetId CreateSound(SoundInfo info, ReadOnlySpan<short> samples) => Api.CreateSound(info, samples);

    /// <summary>Frees a sound made in code, once nothing plays it.</summary>
    public static void DestroySound(AssetId sound) => Api.DestroySound(sound);
}
