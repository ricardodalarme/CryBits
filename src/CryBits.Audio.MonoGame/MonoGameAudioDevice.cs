using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Media;

namespace CryBits.Audio.MonoGame;

/// <summary>
/// The default <see cref="IMonoGameAudioDevice"/>: the real MonoGame audio stack.
/// </summary>
/// <remarks>
/// <para>
/// Sounds are decoded with <see cref="SoundEffect.FromStream"/>; each voice is a
/// <see cref="SoundEffectInstance"/>. Music is a <see cref="Song"/> played by <see cref="MediaPlayer"/>,
/// which is a process-global player.
/// </para>
/// <para>
/// Device failures are classified and swallowed where a frame must survive: a host without audio
/// hardware, a play-limit rejection, or a media-control loss leaves the game silent instead of
/// throwing.
/// </para>
/// </remarks>
public sealed class MonoGameAudioDevice : IMonoGameAudioDevice
{
    /// <inheritdoc />
    public IMonoGameSound LoadSound(ReadOnlySpan<byte> bytes)
    {
        using var stream = new MemoryStream(bytes.ToArray(), writable: false);
        return new MonoGameSound(SoundEffect.FromStream(stream));
    }

    /// <inheritdoc />
    public IMonoGameMusic LoadMusic(string path, string name) =>
        new MonoGameMusic(Song.FromUri(name, new Uri(Path.GetFullPath(path))));

    /// <inheritdoc />
    public void SetMasterVolume(float volume)
    {
        try
        {
            SoundEffect.MasterVolume = volume;
        }
        catch (Exception exception) when (IsDeviceFailure(exception))
        {
            // No audio hardware: the mix stays silent instead of failing the frame.
        }
    }

    /// <inheritdoc />
    public void SetMusicVolume(float volume)
    {
        try
        {
            MediaPlayer.Volume = volume;
        }
        catch (Exception exception) when (IsDeviceFailure(exception))
        {
            // Same as the master volume.
        }
    }

    /// <inheritdoc />
    public void PlayMusic(IMonoGameMusic music, bool loop)
    {
        ArgumentNullException.ThrowIfNull(music);

        try
        {
            MediaPlayer.IsRepeating = loop;
            MediaPlayer.Play(((MonoGameMusic)music).Song);
        }
        catch (Exception exception) when (IsDeviceFailure(exception))
        {
            // A host without media control or audio hardware stays silent.
        }
    }

    /// <inheritdoc />
    public void StopMusic()
    {
        try
        {
            MediaPlayer.Stop();
        }
        catch (Exception exception) when (IsDeviceFailure(exception))
        {
            // Stopping a player that never started must not break the frame.
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        // The static MediaPlayer owns no per-backend resource; the backend stops and disposes tracks.
    }

    /// <summary>Returns whether an exception is a device condition the audio stack can survive.</summary>
    /// <param name="exception">The exception to classify.</param>
    /// <returns><see langword="true"/> for a play-limit, hardware, or device-state failure.</returns>
    internal static bool IsDeviceFailure(Exception exception) => exception is
        InstancePlayLimitException or
        NoAudioHardwareException or
        ObjectDisposedException or
        InvalidOperationException;

    private sealed class MonoGameSound : IMonoGameSound
    {
        private SoundEffect? _effect;

        public MonoGameSound(SoundEffect effect) => _effect = effect;

        public IMonoGameVoice CreateVoice()
        {
            SoundEffect effect = _effect ?? throw new ObjectDisposedException(nameof(MonoGameSound));
            return new MonoGameVoice(effect.CreateInstance());
        }

        public void Dispose()
        {
            _effect?.Dispose();
            _effect = null;
        }
    }

    private sealed class MonoGameVoice : IMonoGameVoice
    {
        private SoundEffectInstance? _instance;

        public MonoGameVoice(SoundEffectInstance instance) => _instance = instance;

        public bool IsStopped => _instance is null || _instance.State == SoundState.Stopped;

        public void Play(float volume, float pan, float pitch, bool loop)
        {
            SoundEffectInstance instance = _instance
                ?? throw new ObjectDisposedException(nameof(MonoGameVoice));

            instance.Volume = volume;
            instance.Pan = pan;
            instance.Pitch = pitch;
            instance.IsLooped = loop;
            instance.Play();
        }

        public void Stop()
        {
            try
            {
                _instance?.Stop();
            }
            catch (Exception exception) when (IsDeviceFailure(exception))
            {
                // A voice whose device is gone is already effectively stopped.
            }
        }

        public void Dispose()
        {
            try
            {
                _instance?.Dispose();
            }
            catch (Exception exception) when (IsDeviceFailure(exception))
            {
                // Same as Stop.
            }

            _instance = null;
        }
    }

    private sealed class MonoGameMusic : IMonoGameMusic
    {
        public MonoGameMusic(Song song) => Song = song;

        public Song Song { get; }

        public void Dispose()
        {
            try
            {
                Song.Dispose();
            }
            catch (Exception exception) when (IsDeviceFailure(exception))
            {
                // A track that cannot be disposed must not break a revision switch.
            }
        }
    }
}
