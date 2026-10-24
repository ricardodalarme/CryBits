namespace CryBits.Audio;

/// <summary>
/// How one sound effect is played.
/// </summary>
/// <remarks>
/// <para>
/// Every value is sanitized on construction, so a backend never has to defend against an out-of-range
/// volume, a non-finite pitch, or a zero instance count arriving from content or a UI slider. Clamping
/// is silent: a game loop must not throw because a volume ended up at 1.2.
/// </para>
/// <para>
/// <see cref="MaxInstances"/> caps how many copies of the same asset may sound at once. It is a
/// per-asset limit, independent of the backend's fixed channel budget.
/// </para>
/// </remarks>
public readonly record struct AudioPlaybackOptions
{
    /// <summary>The quietest volume.</summary>
    public const float MinVolume = 0f;

    /// <summary>The loudest volume.</summary>
    public const float MaxVolume = 1f;

    /// <summary>The hard-left pan.</summary>
    public const float MinPan = -1f;

    /// <summary>The hard-right pan.</summary>
    public const float MaxPan = 1f;

    /// <summary>The slowest pitch shift, one octave down.</summary>
    public const float MinPitch = -1f;

    /// <summary>The fastest pitch shift, one octave up.</summary>
    public const float MaxPitch = 1f;

    /// <summary>Full volume, centered, unshifted, one-shot, one instance.</summary>
    public static readonly AudioPlaybackOptions Default = new(volume: 1f, pan: 0f, pitch: 0f, loop: false, maxInstances: 1);

    /// <summary>Creates playback options, clamping every value into its supported range.</summary>
    /// <param name="volume">
    /// The volume in <see cref="MinVolume"/>..<see cref="MaxVolume"/>. A non-finite value becomes
    /// <see cref="MinVolume"/>, so a bad slider can never full-blast the mix.
    /// </param>
    /// <param name="pan">The pan in <see cref="MinPan"/>..<see cref="MaxPan"/>; non-finite becomes zero.</param>
    /// <param name="pitch">The pitch shift in <see cref="MinPitch"/>..<see cref="MaxPitch"/>; non-finite becomes zero.</param>
    /// <param name="loop">Whether the sound loops until stopped or evicted.</param>
    /// <param name="maxInstances">
    /// The maximum concurrent copies of the same asset; clamped to at least one.
    /// </param>
    public AudioPlaybackOptions(
        float volume = 1f,
        float pan = 0f,
        float pitch = 0f,
        bool loop = false,
        int maxInstances = 1)
    {
        Volume = Sanitize(volume, MinVolume, MaxVolume, MinVolume);
        Pan = Sanitize(pan, MinPan, MaxPan, 0f);
        Pitch = Sanitize(pitch, MinPitch, MaxPitch, 0f);
        Loop = loop;
        _maxInstances = Math.Max(1, maxInstances);
    }

    /// <summary>The sanitized volume in <see cref="MinVolume"/>..<see cref="MaxVolume"/>.</summary>
    public float Volume { get; }

    /// <summary>The sanitized pan in <see cref="MinPan"/>..<see cref="MaxPan"/>.</summary>
    public float Pan { get; }

    /// <summary>The sanitized pitch shift in <see cref="MinPitch"/>..<see cref="MaxPitch"/>.</summary>
    public float Pitch { get; }

    /// <summary>Whether the sound loops until it is stopped or evicted.</summary>
    public bool Loop { get; }

    /// <summary>The maximum concurrent copies of the same asset; at least one.</summary>
    /// <remarks>
    /// A default-constructed value reports one rather than zero, so a backend that receives an
    /// unsanitized default is still asked for a legal channel budget.
    /// </remarks>
    public int MaxInstances => _maxInstances <= 0 ? 1 : _maxInstances;

    private readonly int _maxInstances;

    private static float Sanitize(float value, float minimum, float maximum, float fallback)
    {
        if (!float.IsFinite(value))
        {
            return fallback;
        }

        return float.Clamp(value, minimum, maximum);
    }
}
