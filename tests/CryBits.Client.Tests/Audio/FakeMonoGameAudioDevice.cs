using CryBits.Audio.MonoGame;
using Microsoft.Xna.Framework.Audio;

namespace CryBits.Client.Tests.Audio;

/// <summary>
/// An <see cref="IMonoGameAudioDevice"/> that records device work and can simulate device failures.
/// </summary>
/// <remarks>
/// It also asserts that every device call arrives on the thread that created the backend, which is the
/// thread-affinity contract the real OpenAL context requires.
/// </remarks>
internal sealed class FakeMonoGameAudioDevice : IMonoGameAudioDevice
{
    private readonly int _ownerThreadId = Environment.CurrentManagedThreadId;

    public List<FakeMonoGameSound> Sounds { get; } = [];

    public List<FakeMonoGameVoice> Voices { get; } = [];

    public List<FakeMonoGameMusic> Music { get; } = [];

    public List<(FakeMonoGameMusic Music, bool Loop)> MusicPlays { get; } = [];

    public float MasterVolume { get; private set; } = 1f;

    public float MusicVolume { get; private set; } = 1f;

    public int StopMusicCount { get; private set; }

    public int DisposeCount { get; private set; }

    public int DeviceCallCount { get; private set; }

    public bool ThrowOnCreateVoice { get; set; }

    public bool ThrowOnPlay { get; set; }

    public bool ThrowOnVoiceState { get; set; }

    public bool ThrowOnMusicLoad { get; set; }

    public IMonoGameSound LoadSound(ReadOnlySpan<byte> bytes)
    {
        AssertOwner();
        var sound = new FakeMonoGameSound(this);
        Sounds.Add(sound);
        return sound;
    }

    public IMonoGameMusic LoadMusic(string path, string name)
    {
        AssertOwner();

        if (ThrowOnMusicLoad)
        {
            throw new InvalidDataException("The fake device cannot decode this track.");
        }

        var music = new FakeMonoGameMusic(path);
        Music.Add(music);
        return music;
    }

    public void SetMasterVolume(float volume)
    {
        AssertOwner();
        MasterVolume = volume;
    }

    public void SetMusicVolume(float volume)
    {
        AssertOwner();
        MusicVolume = volume;
    }

    public void PlayMusic(IMonoGameMusic music, bool loop)
    {
        AssertOwner();
        MusicPlays.Add(((FakeMonoGameMusic)music, loop));
    }

    public void StopMusic()
    {
        AssertOwner();
        StopMusicCount++;
    }

    public void Dispose()
    {
        AssertOwner();
        DisposeCount++;
    }

    private void AssertOwner()
    {
        DeviceCallCount++;

        if (Environment.CurrentManagedThreadId != _ownerThreadId)
        {
            throw new InvalidOperationException(
                $"Device work ran on thread {Environment.CurrentManagedThreadId}, not the owner {_ownerThreadId}.");
        }
    }
}

internal sealed class FakeMonoGameSound : IMonoGameSound
{
    public FakeMonoGameSound(FakeMonoGameAudioDevice device) => Device = device;

    public FakeMonoGameAudioDevice Device { get; }

    public bool Disposed { get; private set; }

    public int CreateVoiceCount { get; private set; }

    public IMonoGameVoice CreateVoice()
    {
        CreateVoiceCount++;

        if (Device.ThrowOnCreateVoice)
        {
            throw new InstancePlayLimitException();
        }

        var voice = new FakeMonoGameVoice(Device);
        Device.Voices.Add(voice);
        return voice;
    }

    public void Dispose() => Disposed = true;
}

internal sealed class FakeMonoGameVoice : IMonoGameVoice
{
    public FakeMonoGameVoice(FakeMonoGameAudioDevice device) => Device = device;

    public FakeMonoGameAudioDevice Device { get; }

    public bool Stopped { get; set; } = true;

    public float Pan { get; private set; }

    public float Pitch { get; private set; }

    public float Volume { get; private set; }

    public bool Looped { get; private set; }

    public int PlayCount { get; private set; }

    public int StopCount { get; private set; }

    public bool Disposed { get; private set; }

    public bool IsStopped
    {
        get
        {
            if (Device.ThrowOnVoiceState)
            {
                throw new NoAudioHardwareException("The device is gone.");
            }

            return Stopped;
        }
    }

    public void Play(float volume, float pan, float pitch, bool loop)
    {
        if (Device.ThrowOnPlay)
        {
            throw new NoAudioHardwareException("The device is gone.");
        }

        Volume = volume;
        Pan = pan;
        Pitch = pitch;
        Looped = loop;
        Stopped = false;
        PlayCount++;
    }

    public void Stop()
    {
        Stopped = true;
        StopCount++;
    }

    public void Dispose() => Disposed = true;
}

internal sealed class FakeMonoGameMusic : IMonoGameMusic
{
    public FakeMonoGameMusic(string path) => Path = path;

    public string Path { get; }

    public bool Disposed { get; private set; }

    public void Dispose() => Disposed = true;
}
