using CryBits.Core.Ids;
using System.Globalization;

namespace CryBits.Audio.MonoGame;

/// <summary>
/// The MonoGame implementation of <see cref="IAudioBackend"/>.
/// </summary>
/// <remarks>
/// <para>
/// This type owns policy: asset identity, the fixed channel budget, channel assignment, unload, and
/// music spooling. Device calls go through <see cref="IMonoGameAudioDevice"/>, whose default
/// implementation is the real MonoGame stack. That split keeps the lifecycle testable with a fake
/// device and keeps every MonoGame type in one adapter.
/// </para>
/// <para>
/// Every public member that touches the device must run on the thread that constructed the backend.
/// An OpenAL context is thread-affine, so a content worker may read bytes but must never create or free
/// a handle; the engine enforces the same rule one layer up.
/// </para>
/// <para>
/// Channel bookkeeping separates "stop the voice" from "release the channel". An eviction reassigns the
/// channel inside the allocator before the old voice is stopped, so the eviction path must not release
/// it. A release is guarded by the acquisition token, so a stale index cannot free a channel that has
/// been reassigned.
/// </para>
/// <para>
/// A one-shot that finishes keeps its voice on the channel when <see cref="Update"/> frees the slot, so
/// the next request for the same sound on that channel replays the instance instead of allocating
/// another one. A request for a different sound disposes the retained voice first. Steady footsteps and
/// repeated hits therefore do not allocate a voice per play: allocation happens only when a channel
/// switches sound or is evicted.
/// </para>
/// <para>
/// Music is spooled to a per-process file because MonoGame only plays a <c>Song</c> from a URI. The file
/// and the <c>Song</c> are disposed together when the track is unloaded, whether or not it was ever
/// played.
/// </para>
/// </remarks>
public sealed class MonoGameAudioBackend : IAudioBackend
{
    private static int DirectorySequence;

    private readonly object _gate = new();
    private readonly IMonoGameAudioDevice _device;
    private readonly Dictionary<int, SoundEntry> _sounds = [];
    private readonly Dictionary<int, MusicEntry> _music = [];
    private readonly Channel[] _channels;
    private readonly AudioChannelPool _pool;
    private readonly string _musicDirectory;
    private readonly bool _ownsMusicDirectory;
    private readonly int _ownerThreadId;

    private int _nextSound = 1;
    private int _nextMusic = 1;
    private float _masterVolume = 1f;
    private float _musicVolume = 1f;
    private MusicHandle _currentMusic = MusicHandle.None;
    private bool _disposed;

    /// <summary>Creates a backend over the real MonoGame audio device.</summary>
    /// <param name="options">The backend options, or <see langword="null"/> for the defaults.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <see cref="MonoGameAudioOptions.ChannelCapacity"/> is not positive.
    /// </exception>
    public MonoGameAudioBackend(MonoGameAudioOptions? options = null)
        : this(new MonoGameAudioDevice(), options)
    {
    }

    /// <summary>Creates a backend over a device port.</summary>
    /// <param name="device">The device the backend drives and disposes.</param>
    /// <param name="options">The backend options, or <see langword="null"/> for the defaults.</param>
    /// <exception cref="ArgumentNullException"><paramref name="device"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <see cref="MonoGameAudioOptions.ChannelCapacity"/> is not positive.
    /// </exception>
    /// <remarks>
    /// The constructing thread becomes the owner thread. The backend disposes <paramref name="device"/>
    /// with itself.
    /// </remarks>
    public MonoGameAudioBackend(IMonoGameAudioDevice device, MonoGameAudioOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(device);

        options ??= new MonoGameAudioOptions();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.ChannelCapacity);

        _device = device;
        _ownerThreadId = Environment.CurrentManagedThreadId;

        var capacity = Math.Min(options.ChannelCapacity, MonoGameAudioOptions.MaxChannelCapacity);
        _pool = new AudioChannelPool(capacity);
        _channels = new Channel[capacity];
        for (var i = 0; i < _channels.Length; i++)
        {
            _channels[i] = new Channel();
        }

        _ownsMusicDirectory = options.MusicDirectory is null;
        _musicDirectory = options.MusicDirectory ?? Path.Combine(
            Path.GetTempPath(),
            "crybits-audio",
            string.Create(
                CultureInfo.InvariantCulture,
                $"{Environment.ProcessId}-{Interlocked.Increment(ref DirectorySequence)}"));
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

    /// <summary>The number of loaded sound effects.</summary>
    public int LoadedSoundCount
    {
        get
        {
            lock (_gate)
            {
                return _sounds.Count;
            }
        }
    }

    /// <summary>The number of loaded music tracks.</summary>
    public int LoadedMusicCount
    {
        get
        {
            lock (_gate)
            {
                return _music.Count;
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

        EnsureOwnerThread();
        IMonoGameSound sound = _device.LoadSound(bytes);

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var value = _nextSound++;
            _sounds.Add(value, new SoundEntry(sound, asset));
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

        EnsureOwnerThread();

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
            IMonoGameMusic music = _device.LoadMusic(path, path);

            lock (_gate)
            {
                if (_disposed)
                {
                    music.Dispose();
                    TryDelete(path);
                    throw new ObjectDisposedException(nameof(MonoGameAudioBackend));
                }

                _music.Add(value, new MusicEntry(music, path));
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
        EnsureOwnerThread();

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
                // The allocator already reassigned the channel to this request: stop the old voice only.
                StopVoice(acquisition.EvictedChannel);
            }

            Channel channel = _channels[acquisition.Channel];
            channel.Token = acquisition.Token;

            if (channel.Voice is null || channel.Sound != sound)
            {
                DisposeVoice(channel);

                try
                {
                    channel.Voice = entry.Sound.CreateVoice();
                }
                catch (Exception exception) when (MonoGameAudioDevice.IsDeviceFailure(exception))
                {
                    ReleaseChannel(acquisition.Channel);
                    return;
                }

                channel.Sound = sound;
            }

            try
            {
                channel.Voice!.Play(options.Volume, options.Pan, options.Pitch, options.Loop);
            }
            catch (Exception exception) when (MonoGameAudioDevice.IsDeviceFailure(exception))
            {
                ReleaseChannel(acquisition.Channel);
            }
        }
    }

    /// <inheritdoc />
    public void PlayMusic(MusicHandle music, float volume, bool loop)
    {
        EnsureOwnerThread();

        lock (_gate)
        {
            if (_disposed || !_music.TryGetValue(music.Value, out MusicEntry entry))
            {
                return;
            }

            _musicVolume = float.IsFinite(volume) ? float.Clamp(volume, 0f, 1f) : 0f;
            _device.SetMusicVolume(_masterVolume * _musicVolume);
            _device.PlayMusic(entry.Music, loop);
            _currentMusic = music;
        }
    }

    /// <inheritdoc />
    public void StopMusic()
    {
        EnsureOwnerThread();

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _device.StopMusic();
            _currentMusic = MusicHandle.None;
        }
    }

    /// <inheritdoc />
    public void StopAll()
    {
        EnsureOwnerThread();

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            for (var i = 0; i < _channels.Length; i++)
            {
                ReleaseChannel(i);
            }

            _pool.ReleaseAll();
            _device.StopMusic();
            _currentMusic = MusicHandle.None;
        }
    }

    /// <inheritdoc />
    public void SetMasterVolume(float volume)
    {
        EnsureOwnerThread();

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _masterVolume = float.IsFinite(volume) ? float.Clamp(volume, 0f, 1f) : 0f;
            _device.SetMasterVolume(_masterVolume);
            _device.SetMusicVolume(_masterVolume * _musicVolume);
        }
    }

    /// <inheritdoc />
    public void Update()
    {
        EnsureOwnerThread();

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            for (var i = 0; i < _channels.Length; i++)
            {
                Channel channel = _channels[i];
                if (!_pool.IsActive(i) || channel.Voice is null)
                {
                    continue;
                }

                bool stopped;
                try
                {
                    stopped = channel.Voice.IsStopped;
                }
                catch (Exception exception) when (MonoGameAudioDevice.IsDeviceFailure(exception))
                {
                    stopped = true;
                }

                if (stopped)
                {
                    // Keep the stopped voice and its sound tag: the next request for the same sound on
                    // this channel can replay the instance instead of allocating one. The channel itself
                    // is free, and a request for a different sound disposes the retained voice.
                    FinishChannel(i);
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

        EnsureOwnerThread();

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            for (var i = 0; i < _channels.Length; i++)
            {
                if (_channels[i].Sound == sound)
                {
                    ReleaseChannel(i);
                }
            }

            if (_sounds.Remove(sound.Value, out SoundEntry entry))
            {
                DisposeSound(entry.Sound);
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

        EnsureOwnerThread();

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (_currentMusic == music)
            {
                _device.StopMusic();
                _currentMusic = MusicHandle.None;
            }

            if (_music.Remove(music.Value, out MusicEntry entry))
            {
                DisposeMusic(entry.Music);
                TryDelete(entry.Path);
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        EnsureOwnerThread();

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            for (var i = 0; i < _channels.Length; i++)
            {
                ReleaseChannel(i);
            }

            _pool.ReleaseAll();
            _device.StopMusic();

            foreach (SoundEntry sound in _sounds.Values)
            {
                DisposeSound(sound.Sound);
            }

            _sounds.Clear();

            foreach (MusicEntry music in _music.Values)
            {
                DisposeMusic(music.Music);
                TryDelete(music.Path);
            }

            _music.Clear();
            _currentMusic = MusicHandle.None;
            _disposed = true;

            try
            {
                _device.Dispose();
            }
            catch (Exception exception) when (MonoGameAudioDevice.IsDeviceFailure(exception))
            {
                // A device that already tore itself down is still disposed from our point of view.
            }

            if (_ownsMusicDirectory)
            {
                TryDeleteDirectory(_musicDirectory);
            }
        }
    }

    private void StopVoice(int index)
    {
        Channel channel = _channels[index];

        if (channel.Voice is { } voice)
        {
            try
            {
                voice.Stop();
            }
            catch (Exception exception) when (MonoGameAudioDevice.IsDeviceFailure(exception))
            {
                // A voice whose device is gone is already effectively stopped.
            }

            DisposeVoice(channel);
        }

        channel.Sound = SoundHandle.None;
        channel.Token = 0;
    }

    private void ReleaseChannel(int index)
    {
        Channel channel = _channels[index];
        long token = channel.Token;
        StopVoice(index);
        _pool.Release(index, token);
    }

    private void FinishChannel(int index)
    {
        Channel channel = _channels[index];
        long token = channel.Token;
        channel.Token = 0;
        _pool.Release(index, token);
    }

    private static void DisposeVoice(Channel channel)
    {
        if (channel.Voice is { } voice)
        {
            try
            {
                voice.Dispose();
            }
            catch (Exception exception) when (MonoGameAudioDevice.IsDeviceFailure(exception))
            {
                // The channel is cleared either way.
            }

            channel.Voice = null;
        }
    }

    private static void DisposeSound(IMonoGameSound sound)
    {
        try
        {
            sound.Dispose();
        }
        catch (Exception exception) when (MonoGameAudioDevice.IsDeviceFailure(exception))
        {
            // A sound whose device is gone is already effectively freed.
        }
    }

    private static void DisposeMusic(IMonoGameMusic music)
    {
        try
        {
            music.Dispose();
        }
        catch (Exception exception) when (MonoGameAudioDevice.IsDeviceFailure(exception))
        {
            // A track whose device is gone is already effectively freed.
        }
    }

    private void EnsureOwnerThread()
    {
        if (Environment.CurrentManagedThreadId != _ownerThreadId)
        {
            throw new InvalidOperationException(
                "MonoGame audio device work must run on the thread that created the backend.");
        }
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

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path) && Directory.GetFileSystemEntries(path).Length == 0)
            {
                Directory.Delete(path);
            }
        }
        catch (IOException)
        {
            // A directory another process still uses is left in place.
        }
        catch (UnauthorizedAccessException)
        {
            // Same as an IOException.
        }
    }

    private sealed class Channel
    {
        public IMonoGameVoice? Voice;
        public SoundHandle Sound;
        public long Token;
    }

    private readonly record struct SoundEntry(IMonoGameSound Sound, AssetId Asset);

    private readonly record struct MusicEntry(IMonoGameMusic Music, string Path);
}
