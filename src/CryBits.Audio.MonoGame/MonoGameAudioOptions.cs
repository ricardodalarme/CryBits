namespace CryBits.Audio.MonoGame;

/// <summary>
/// Configuration of the MonoGame audio backend.
/// </summary>
/// <remarks>
/// The channel capacity is the fixed voice budget: it bounds how many <c>SoundEffectInstance</c> values
/// exist at once, so a stream of short sounds can never allocate without limit. Music is streamed
/// through the global media player and does not consume a sound channel.
/// </remarks>
public sealed record MonoGameAudioOptions
{
    /// <summary>The channel budget used when none is configured.</summary>
    public const int DefaultChannelCapacity = 32;

    /// <summary>The largest channel budget a backend accepts.</summary>
    /// <remarks>
    /// The budget is a hard array bound. Clamping a content or configuration mistake to this value keeps
    /// a bad number from reserving an unbounded number of voices.
    /// </remarks>
    public const int MaxChannelCapacity = 256;

    /// <summary>The number of sound channels; values above the maximum are clamped.</summary>
    /// <remarks>
    /// A non-positive value is rejected rather than clamped: a backend with no channel would silently
    /// drop every sound.
    /// </remarks>
    public int ChannelCapacity { get; init; } = DefaultChannelCapacity;

    /// <summary>
    /// The directory streamed music is spooled to, or <see langword="null"/> for a per-process
    /// directory under the system temporary directory.
    /// </summary>
    /// <remarks>
    /// <c>MediaPlayer</c> plays a <c>Song</c>, and MonoGame only exposes <c>Song.FromUri</c>, so encoded
    /// music bytes must exist as a file while the track is loaded. The backend deletes every file it
    /// spooled when the track is unloaded or the backend is disposed.
    /// </remarks>
    public string? MusicDirectory { get; init; }
}
