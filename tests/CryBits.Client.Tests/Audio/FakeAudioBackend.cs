using CryBits.Audio;
using CryBits.Content.Assets;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Client.Tests.Audio;

/// <summary>An <see cref="IAudioBackend"/> that records every call instead of touching a device.</summary>
internal sealed class FakeAudioBackend : IAudioBackend
{
    private readonly int _ownerThreadId = Environment.CurrentManagedThreadId;
    private int _nextSound = 1;
    private int _nextMusic = 1;

    public List<AssetId> LoadedSounds { get; } = [];

    public List<AssetId> LoadedMusic { get; } = [];

    public List<(SoundHandle Handle, AudioPlaybackOptions Options)> Plays { get; } = [];

    public List<(MusicHandle Handle, float Volume, bool Loop)> MusicPlays { get; } = [];

    public List<SoundHandle> UnloadedSounds { get; } = [];

    public List<MusicHandle> UnloadedMusic { get; } = [];

    public int UpdateCount { get; private set; }

    public int DisposeCount { get; private set; }

    public int StopMusicCount { get; private set; }

    public int StopAllCount { get; private set; }

    public float MasterVolume { get; private set; } = 1f;

    public bool ThrowOnLoad { get; set; }

    public bool RefuseLoad { get; set; }

    public bool AssertOwnerThread { get; set; }

    public Action<AssetId>? OnLoadSound { get; set; }

    public Action<AssetId>? OnLoadMusic { get; set; }

    public int BackendCallCount { get; private set; }

    public int OwnerThreadId => _ownerThreadId;

    public SoundHandle LoadSound(AssetId asset, ReadOnlySpan<byte> bytes)
    {
        AssertCall();
        LoadedSounds.Add(asset);
        OnLoadSound?.Invoke(asset);

        if (ThrowOnLoad)
        {
            throw new InvalidDataException("The fake backend cannot decode this sound.");
        }

        return RefuseLoad ? SoundHandle.None : new SoundHandle(_nextSound++);
    }

    public MusicHandle LoadMusic(AssetId asset, ReadOnlySpan<byte> bytes)
    {
        AssertCall();
        LoadedMusic.Add(asset);
        OnLoadMusic?.Invoke(asset);

        if (ThrowOnLoad)
        {
            throw new InvalidDataException("The fake backend cannot decode this music.");
        }

        return RefuseLoad ? MusicHandle.None : new MusicHandle(_nextMusic++);
    }

    public void Play(SoundHandle sound, AudioPlaybackOptions options)
    {
        AssertCall();
        Plays.Add((sound, options));
    }

    public void PlayMusic(MusicHandle music, float volume, bool loop)
    {
        AssertCall();
        MusicPlays.Add((music, volume, loop));
    }

    public void StopMusic()
    {
        AssertCall();
        StopMusicCount++;
    }

    public void StopAll()
    {
        AssertCall();
        StopAllCount++;
    }

    public void SetMasterVolume(float volume)
    {
        AssertCall();
        MasterVolume = volume;
    }

    public void Update()
    {
        AssertCall();
        UpdateCount++;
    }

    public void UnloadSound(SoundHandle sound)
    {
        AssertCall();
        UnloadedSounds.Add(sound);
    }

    public void UnloadMusic(MusicHandle music)
    {
        AssertCall();
        UnloadedMusic.Add(music);
    }

    public void Dispose()
    {
        AssertCall();
        DisposeCount++;
    }

    private void AssertCall()
    {
        BackendCallCount++;

        if (AssertOwnerThread && Environment.CurrentManagedThreadId != _ownerThreadId)
        {
            throw new InvalidOperationException(
                $"The fake backend was called on thread {Environment.CurrentManagedThreadId}, not its owner {_ownerThreadId}.");
        }
    }
}

/// <summary>Builds audio test catalogs and revision-scoped byte sources.</summary>
internal static class AudioTestContent
{
    public static AssetDescriptor Sound(AssetId id, string bytes = "sound-bytes") =>
        new(id, AssetKind.Sound, ContentHash.FromUtf8(bytes), 0, 0, 0, 0, 0);

    public static AssetDescriptor Music(AssetId id, string bytes = "music-bytes") =>
        new(id, AssetKind.Music, ContentHash.FromUtf8(bytes), 0, 0, 0, 0, 0);

    public static AssetDescriptor Texture(AssetId id) =>
        new(id, AssetKind.Texture, ContentHash.FromUtf8("texture"), 4, 4, 0, 0, 0);

    public static AssetCatalog Catalog(params AssetDescriptor[] assets) => new(assets);

    public static FakeAudioAssetSource Source(params AssetDescriptor[] assets)
    {
        var source = new FakeAudioAssetSource();
        foreach (AssetDescriptor asset in assets)
        {
            source.Set(asset.Id, asset.Kind == AssetKind.Sound ? [1, 2, 3] : [4, 5, 6]);
        }

        return source;
    }
}

/// <summary>An in-memory <see cref="IAudioAssetSource"/>.</summary>
internal sealed class FakeAudioAssetSource : IAudioAssetSource
{
    private readonly Dictionary<AssetId, byte[]> _bytes = [];

    public int ReadCount { get; private set; }

    public void Set(AssetId id, byte[] bytes) => _bytes[id] = bytes;

    public void Remove(AssetId id) => _bytes.Remove(id);

    public bool TryGet(AssetId id, out ReadOnlyMemory<byte> bytes)
    {
        ReadCount++;

        if (_bytes.TryGetValue(id, out byte[]? stored))
        {
            bytes = stored;
            return true;
        }

        bytes = default;
        return false;
    }
}
