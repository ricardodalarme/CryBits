using CryBits.Core.Ids;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Media;
using System.Globalization;

namespace CryBits.Audio.MonoGame;

/// <summary>
/// The MonoGame implementation of <see cref="IAudioBackend"/>.
/// </summary>
/// <remarks>
/// <para>
/// Sounds are decoded into <see cref="SoundEffect"/> values and played through a fixed array of
/// <see cref="SoundEffectInstance"/> channels allocated by <see cref="AudioChannelPool"/>. Music uses
/// <see cref="Song"/> plus <see cref="MediaPlayer"/>, which is the only public MonoGame path for a
/// streamed track; because that path only accepts a URI, the encoded bytes are spooled to a
/// per-process file that is deleted when the track is unloaded.
/// </para>
/// <para>
/// Every public member is serialized on one gate. Content loading may call
/// <see cref="LoadSound"/> and <see cref="LoadMusic"/> from a worker thread; playback, unloading, and
/// disposal stay on the audio owner's thread. A handle the backend no longer knows is ignored, never
/// thrown, so a race with a content switch cannot break the frame.
/// </para>
/// <para>
/// There is no legacy audio stack here, and no per-frame allocation on the steady path: a channel reuses
/// its instance while it plays the same sound.
/// </para>
/// </remarks>
public sealed class MonoGameAudioBackend : IAudioBackend
{
    private readonly object _gate = new();
    private readonly Dictionary<int, SoundEntry> _sounds = [];
    private readonly Dictionary<int, MusicEntry> _music = [];
    private readonly Channel[] _channels;
    private readonly AudioChannelPool _pool;
    private readonly string _musicDirectory;

    private int _nextSound = 1;
    private int _nextMusic = 1;
    private float _masterVolume = 1f;
    private float _musicVolume = 1f;
    private MusicHandle _currentMusic = MusicHandle.None;
    private bool _disposed;

    /// <summary>Creates a backend over the MonoGame audio device.</summary>
    /// <param name="options">The backend options, or <see langword="null"/> for the defaults.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <see cref="MonoGameAudioOptions.ChannelCapacity"/> is not positive.
    /// </exception>
    public MonoGameAudioBackend(MonoGameAudioOptions? options = null)
    {
        options ??= new MonoGameAudioOptions();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.ChannelCapacity);

        _pool = new AudioChannelPool(options.ChannelCapacity);
        _channels = new Channel[options.ChannelCapacity];
        for (var i = 0; i < _channels.Length; i++)
        {
            _channels[i] = new Channel();
        }

        _musicDirectory = options.MusicDirectory ?? Path.Combine(
            Path.GetTempPath(),
            "crybits-audio",
            Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>The fixed number of sound channels.</summary>
    public int ChannelCapacity => _channels.Length;

    /// <summary>The number of channels currently sounding.</summary>
    public int ActiveChannelCount
    {
        get
        {
            lock (_gate)
            {
                return _pool.ActiveCount;
            }
        }
    }

    /// <inheritdoc />
    public SoundHandle LoadSound(AssetId asset, ReadOnlySpan<byte> bytes)
    {
        if (asset.IsEmpty)
        {
            return SoundHandle.None;
        }

        SoundEffect effect;
        using (var stream = new MemoryStream(bytes.ToArray(), writable: false))
        {
            effect = SoundEffect.FromStream(stream);
        }

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var value = _nextSound++;
            _sounds.Add(value, new SoundEntry(effect, asset));
            return new SoundHandle(value);
        }
    }

    /// <inheritdoc />
    public MusicHandle LoadMusic(AssetId asset, ReadOnlySpan<byte> bytes)
    {
        if (asset.IsEmpty)
        {
            return MusicHandle.None;
        }

        int value;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            value = _nextMusic++;
            Directory.CreateDirectory(_musicDirectory);
        }

        string path = Path.Combine(
            _musicDirectory,
            string.Create(CultureInfo.InvariantCulture, $"{asset.Value:N}-{value}.audio"));

        try
        {
            File.WriteAllBytes(path, bytes.ToArray());
            Song song = Song.FromUri(path, new Uri(Path.GetFullPath(path)));

            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                _music.Add(value, new MusicEntry(song, asset, path));
                return new MusicHandle(value);
            }
        }
        catch
        {
            TryDelete(path);
            throw;
        }
    }

    /// <inheritdoc />
    public void Play(SoundHandle sound, AudioPlaybackOptions options)
    {
        lock (_gate)
        {
            if (_disposed || !_sounds.TryGetValue(sound.Value, out SoundEntry entry))
            {
                return;
            }

            AudioChannelAcquisition acquisition = _pool.Acquire(entry.Asset, options.Loop, options.MaxInstances);
            if (!acquisition.Success)
            {
                return;
            }

            if (acquisition.EvictedChannel >= 0)
            {
                StopChannel(acquisition.EvictedChannel);
            }

            Channel channel = _channels[acquisition.Channel];
            if (channel.Instance is null || channel.Sound != sound)
            {
                channel.Instance?.Dispose();
                channel.Instance = entry.Effect.CreateInstance();
                channel.Sound = sound;
            }

            SoundEffectInstance instance = channel.Instance;
            instance.Volume = options.Volume;
            instance.Pan = options.Pan;
            instance.Pitch = options.Pitch;
            instance.IsLooped = options.Loop;
            instance.Play();
        }
    }

    /// <inheritdoc />
    public void PlayMusic(MusicHandle music, float volume, bool loop)
    {
        lock (_gate)
        {
            if (_disposed || !_music.TryGetValue(music.Value, out MusicEntry entry))
            {
                return;
            }

            _musicVolume = float.IsFinite(volume) ? float.Clamp(volume, 0f, 1f) : 0f;
            MediaPlayer.Volume = _masterVolume * _musicVolume;
            MediaPlayer.IsRepeating = loop;

            try
            {
                MediaPlayer.Play(entry.Song);
                _currentMusic = music;
            }
            catch (Exception exception) when (exception is InvalidOperationException or NoAudioHardwareException)
            {
                // A host that lost media control, or that runs without an audio device, stays silent
                // instead of failing the frame.
                _currentMusic = MusicHandle.None;
            }
        }
    }

    /// <inheritdoc />
    public void StopMusic()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            MediaPlayer.Stop();
            _currentMusic = MusicHandle.None;
        }
    }

    /// <inheritdoc />
    public void StopAll()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            for (var i = 0; i < _channels.Length; i++)
            {
                StopChannel(i);
            }

            _pool.ReleaseAll();
            MediaPlayer.Stop();
            _currentMusic = MusicHandle.None;
        }
    }

    /// <inheritdoc />
    public void SetMasterVolume(float volume)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _masterVolume = float.IsFinite(volume) ? float.Clamp(volume, 0f, 1f) : 0f;
            SoundEffect.MasterVolume = _masterVolume;
            MediaPlayer.Volume = _masterVolume * _musicVolume;
        }
    }

    /// <inheritdoc />
    public void Update()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            for (var i = 0; i < _channels.Length; i++)
            {
                Channel channel = _channels[i];
                if (!_pool.IsActive(i) || channel.Instance is null)
                {
                    continue;
                }

                if (channel.Instance.State == SoundState.Stopped)
                {
                    StopChannel(i);
                }
            }
        }
    }

    /// <inheritdoc />
    public void UnloadSound(SoundHandle sound)
    {
        if (sound.IsNone)
        {
            return;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            for (var i = 0; i < _channels.Length; i++)
            {
                if (_pool.IsActive(i) && _channels[i].Sound == sound)
                {
                    StopChannel(i);
                }
            }

            if (_sounds.Remove(sound.Value, out SoundEntry entry))
            {
                entry.Effect.Dispose();
            }
        }
    }

    /// <inheritdoc />
    public void UnloadMusic(MusicHandle music)
    {
        if (music.IsNone)
        {
            return;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (_currentMusic == music)
            {
                MediaPlayer.Stop();
                _currentMusic = MusicHandle.None;
            }

            if (_music.Remove(music.Value, out MusicEntry entry))
            {
                TryDelete(entry.Path);
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            for (var i = 0; i < _channels.Length; i++)
            {
                StopChannel(i);
            }

            _pool.ReleaseAll();
            MediaPlayer.Stop();

            foreach (SoundEntry sound in _sounds.Values)
            {
                sound.Effect.Dispose();
            }

            _sounds.Clear();

            foreach (MusicEntry music in _music.Values)
            {
                TryDelete(music.Path);
            }

            _music.Clear();
            _currentMusic = MusicHandle.None;
            _disposed = true;
        }
    }

    private void StopChannel(int index)
    {
        Channel channel = _channels[index];

        if (channel.Instance is { } instance)
        {
            try
            {
                instance.Stop();
            }
            catch (ObjectDisposedException)
            {
                // The device may have released an instance first; the channel is reset either way.
            }

            instance.Dispose();
            channel.Instance = null;
        }

        channel.Sound = SoundHandle.None;
        _pool.Release(index);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // A spooled track that cannot be deleted is harmless; the process temp directory owns it.
        }
        catch (UnauthorizedAccessException)
        {
            // Same as an IOException: never break the game loop over a temp file.
        }
    }

    private sealed class Channel
    {
        public SoundEffectInstance? Instance;
        public SoundHandle Sound;
    }

    private readonly record struct SoundEntry(SoundEffect Effect, AssetId Asset);

    private readonly record struct MusicEntry(Song Song, AssetId Asset, string Path);
}
