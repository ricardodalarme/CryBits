namespace CryBits.Audio.MonoGame;

/// <summary>
/// The device port the MonoGame backend drives.
/// </summary>
/// <remarks>
/// <para>
/// The backend owns policy — asset identity, the fixed channel budget, pooling, unload, and music
/// spooling. This port owns the device. The split keeps the policy testable without an audio device and
/// keeps every MonoGame type in one adapter.
/// </para>
/// <para>
/// Every member is called on the backend's owner thread. The engine may read encoded bytes on a worker,
/// but it never touches this port there: an OpenAL context is thread-affine.
/// </para>
/// <para>
/// The port never throws for a device failure it can classify; it may throw for a malformed payload,
/// which the engine turns into a diagnostic.
/// </para>
/// </remarks>
public interface IMonoGameAudioDevice : IDisposable
{
    /// <summary>Decodes and loads a sound effect.</summary>
    /// <param name="bytes">The encoded sound bytes; never empty.</param>
    /// <returns>The loaded sound.</returns>
    IMonoGameSound LoadSound(ReadOnlySpan<byte> bytes);

    /// <summary>Loads a streamed music track from a spooled file.</summary>
    /// <param name="path">The path of the spooled file.</param>
    /// <param name="name">The diagnostic name of the track.</param>
    /// <returns>The loaded track.</returns>
    IMonoGameMusic LoadMusic(string path, string name);

    /// <summary>Sets the device-wide sound volume applied to every voice.</summary>
    /// <param name="volume">The volume in 0..1.</param>
    void SetMasterVolume(float volume);

    /// <summary>Sets the music player volume.</summary>
    /// <param name="volume">The volume in 0..1.</param>
    void SetMusicVolume(float volume);

    /// <summary>Starts or replaces the current music track.</summary>
    /// <param name="music">The track to play.</param>
    /// <param name="loop">Whether the track repeats.</param>
    void PlayMusic(IMonoGameMusic music, bool loop);

    /// <summary>Stops the current music track.</summary>
    void StopMusic();
}

/// <summary>One loaded sound effect.</summary>
public interface IMonoGameSound : IDisposable
{
    /// <summary>Creates one voice from this sound.</summary>
    /// <returns>A voice that can be configured and played once per start.</returns>
    /// <exception cref="Exception">The device refused another voice; the backend treats this as a
    /// device failure and releases its channel.</exception>
    IMonoGameVoice CreateVoice();
}

/// <summary>One playing (or reusable) sound voice.</summary>
public interface IMonoGameVoice : IDisposable
{
    /// <summary>Returns whether the voice has finished or was never started.</summary>
    bool IsStopped { get; }

    /// <summary>Starts the voice with the given mix.</summary>
    /// <param name="volume">The volume in 0..1.</param>
    /// <param name="pan">The pan in -1..1.</param>
    /// <param name="pitch">The pitch shift in -1..1.</param>
    /// <param name="loop">Whether the voice repeats.</param>
    void Play(float volume, float pan, float pitch, bool loop);

    /// <summary>Stops the voice.</summary>
    void Stop();
}

/// <summary>One loaded, streamed music track.</summary>
public interface IMonoGameMusic : IDisposable
{
}
