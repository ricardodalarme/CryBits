using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;

namespace CryBits.Audio;

/// <summary>
/// The playback backend an <see cref="AudioEngine"/> drives.
/// </summary>
/// <remarks>
/// <para>
/// The backend owns device resources and the fixed channel budget; the engine owns asset identity,
/// content activation, and diagnostics. A backend never reports a missing asset by throwing: a handle
/// that names no sound is simply not played, and the engine is the layer that records why.
/// </para>
/// <para>
/// Handles are opaque integers. <see cref="LoadSound"/> and <see cref="LoadMusic"/> may be called from
/// a content-loading worker; every other member belongs to the owner thread, which also serializes
/// calls to <see cref="Play"/>, <see cref="Update"/>, and <see cref="Dispose"/>.
/// </para>
/// <para>
/// <see cref="UnloadSound"/> and <see cref="UnloadMusic"/> exist because content activation must free
/// an asset that the new revision removed. Unloading stops any voice of that asset first, then frees
/// the device resource.
/// </para>
/// </remarks>
public interface IAudioBackend
{
    /// <summary>Decodes and loads a sound effect.</summary>
    /// <param name="asset">The asset identity the handle belongs to.</param>
    /// <param name="bytes">The encoded sound bytes; never empty.</param>
    /// <returns>The handle to play, or <see cref="SoundHandle.None"/> when the backend refused it.</returns>
    SoundHandle LoadSound(AssetId asset, ReadOnlySpan<byte> bytes);

    /// <summary>Loads a streamed music track.</summary>
    /// <param name="asset">The asset identity the handle belongs to.</param>
    /// <param name="bytes">The encoded music bytes; never empty.</param>
    /// <returns>The handle to play, or <see cref="MusicHandle.None"/> when the backend refused it.</returns>
    MusicHandle LoadMusic(AssetId asset, ReadOnlySpan<byte> bytes);

    /// <summary>Starts one sound on a pooled channel.</summary>
    /// <param name="sound">A handle returned by <see cref="LoadSound"/>.</param>
    /// <param name="options">The already-sanitized playback options.</param>
    void Play(SoundHandle sound, AudioPlaybackOptions options);

    /// <summary>Starts or replaces the music track.</summary>
    /// <param name="music">A handle returned by <see cref="LoadMusic"/>.</param>
    /// <param name="volume">The track volume in 0..1; the engine sanitized it.</param>
    /// <param name="loop">Whether the track repeats.</param>
    void PlayMusic(MusicHandle music, float volume, bool loop);

    /// <summary>Stops the current music track.</summary>
    void StopMusic();

    /// <summary>Stops every sound and the music track.</summary>
    void StopAll();

    /// <summary>Sets the master volume applied to sounds and music.</summary>
    /// <param name="volume">The master volume in 0..1; the engine sanitized it.</param>
    void SetMasterVolume(float volume);

    /// <summary>Advances the backend once per frame, pruning finished one-shots.</summary>
    void Update();

    /// <summary>Frees one sound, stopping any of its voices first.</summary>
    /// <param name="sound">The handle to free; <see cref="SoundHandle.None"/> is ignored.</param>
    void UnloadSound(SoundHandle sound);

    /// <summary>Frees one music track, stopping it first when it is current.</summary>
    /// <param name="music">The handle to free; <see cref="MusicHandle.None"/> is ignored.</param>
    void UnloadMusic(MusicHandle music);

    /// <summary>Stops everything and frees every device resource.</summary>
    void Dispose();
}

/// <summary>
/// The destination for non-fatal audio diagnostics.
/// </summary>
/// <remarks>
/// The engine reports a missing asset, an undecodable payload, and a failed content load here. A game
/// loop never observes those conditions as exceptions.
/// </remarks>
public interface IAudioDiagnostics
{
    /// <summary>Records one diagnostic.</summary>
    /// <param name="diagnostic">The diagnostic to record.</param>
    void Report(in Diagnostic diagnostic);
}

/// <summary>The stable diagnostic codes the audio engine reports.</summary>
public static class AudioDiagnosticCodes
{
    /// <summary>The active content revision has no asset with the requested identity.</summary>
    public const string MissingAsset = "audio.asset.missing";

    /// <summary>The asset exists but its bytes could not be read.</summary>
    public const string UnreadableAsset = "audio.asset.unreadable";

    /// <summary>The bytes were read but the backend could not decode them.</summary>
    public const string UndecodableAsset = "audio.asset.undecodable";

    /// <summary>The sound is not loaded in the active revision and will stay silent.</summary>
    public const string UnloadedSound = "audio.sound.unloaded";

    /// <summary>The music is not loaded in the active revision and will stay silent.</summary>
    public const string UnloadedMusic = "audio.music.unloaded";
}

/// <summary>An <see cref="IAudioDiagnostics"/> that discards everything.</summary>
public sealed class NullAudioDiagnostics : IAudioDiagnostics
{
    /// <summary>The shared instance.</summary>
    public static readonly NullAudioDiagnostics Instance = new();

    private NullAudioDiagnostics()
    {
    }

    /// <inheritdoc />
    public void Report(in Diagnostic diagnostic)
    {
    }
}

/// <summary>
/// An <see cref="IAudioDiagnostics"/> that keeps every diagnostic for a host or a test to inspect.
/// </summary>
/// <remarks>The sink is not thread-safe; one audio engine owns it.</remarks>
public sealed class CollectingAudioDiagnostics : IAudioDiagnostics
{
    private readonly List<Diagnostic> _items = [];

    /// <summary>The recorded diagnostics in report order.</summary>
    public IReadOnlyList<Diagnostic> Items => _items;

    /// <summary>The number of recorded diagnostics.</summary>
    public int Count => _items.Count;

    /// <inheritdoc />
    public void Report(in Diagnostic diagnostic) => _items.Add(diagnostic);

    /// <summary>Forgets every recorded diagnostic.</summary>
    public void Clear() => _items.Clear();
}
