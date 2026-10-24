using CryBits.Audio;
using CryBits.Audio.MonoGame;
using CryBits.Core.Ids;

namespace CryBits.Client.Tests.Audio;

/// <summary>The MonoGame backend's channel, music, and owner-thread lifecycle.</summary>
public sealed class MonoGameAudioBackendTests
{
    private static readonly AudioPlaybackOptions OneShot = new();
    private static readonly byte[] SoundBytes = [1, 2, 3];
    private static readonly byte[] MusicBytes = [4, 5, 6];

    [Fact]
    public void Play_WhenAChannelIsEvicted_KeepsTheNewAssignment()
    {
        (MonoGameAudioBackend backend, FakeMonoGameAudioDevice device, string directory) = NewBackend(capacity: 2);
        using (backend)
        {
            SoundHandle first = backend.LoadSound(AssetId.New(), SoundBytes);
            SoundHandle second = backend.LoadSound(AssetId.New(), SoundBytes);
            SoundHandle third = backend.LoadSound(AssetId.New(), SoundBytes);
            SoundHandle fourth = backend.LoadSound(AssetId.New(), SoundBytes);

            backend.Play(first, OneShot);
            backend.Play(second, OneShot);
            Assert.Equal(2, backend.ActiveChannelCount);

            backend.Play(third, OneShot);

            // The evicted voice is stopped, but the channel stays assigned: the allocator already
            // handed it to the new sound. The old bug released it and dropped ActiveCount to one.
            Assert.Equal(2, backend.ActiveChannelCount);
            Assert.True(device.Voices[0].Disposed);
            Assert.False(device.Voices[2].Disposed);
            Assert.False(device.Voices[2].Stopped);

            backend.Play(fourth, OneShot);

            Assert.Equal(2, backend.ActiveChannelCount);
            Assert.True(device.Voices[1].Disposed);
            Assert.False(device.Voices[2].Disposed);
            Assert.False(device.Voices[2].Stopped);
        }

        DeleteDirectory(directory);
    }

    [Fact]
    public void Play_WhenEveryChannelLoops_RefusesWithoutBreakingBookkeeping()
    {
        (MonoGameAudioBackend backend, FakeMonoGameAudioDevice device, string directory) = NewBackend(capacity: 2);
        using (backend)
        {
            SoundHandle first = backend.LoadSound(AssetId.New(), SoundBytes);
            SoundHandle second = backend.LoadSound(AssetId.New(), SoundBytes);
            SoundHandle third = backend.LoadSound(AssetId.New(), SoundBytes);

            backend.Play(first, new AudioPlaybackOptions(loop: true));
            backend.Play(second, new AudioPlaybackOptions(loop: true));
            backend.Play(third, OneShot);

            Assert.Equal(2, backend.ActiveChannelCount);
            Assert.Equal(2, device.Voices.Count);
            Assert.All(device.Voices, voice => Assert.False(voice.Disposed));
        }

        DeleteDirectory(directory);
    }

    [Fact]
    public void Update_PrunesAFinishedVoiceAndFreesItsChannelForReuse()
    {
        (MonoGameAudioBackend backend, FakeMonoGameAudioDevice device, string directory) = NewBackend(capacity: 2);
        using (backend)
        {
            SoundHandle sound = backend.LoadSound(AssetId.New(), SoundBytes);
            backend.Play(sound, OneShot);
            device.Voices[0].Stopped = true;

            backend.Update();

            Assert.Equal(0, backend.ActiveChannelCount);
            Assert.False(device.Voices[0].Disposed);

            backend.Play(sound, OneShot);

            Assert.Equal(1, backend.ActiveChannelCount);
            Assert.Single(device.Voices);
            Assert.Equal(2, device.Voices[0].PlayCount);
            Assert.Equal(1, device.Sounds[0].CreateVoiceCount);
        }

        DeleteDirectory(directory);
    }

    [Fact]
    public void Update_WhenTheVoiceStateThrows_ReleasesTheChannel()
    {
        (MonoGameAudioBackend backend, FakeMonoGameAudioDevice device, string directory) = NewBackend(capacity: 2);
        using (backend)
        {
            SoundHandle sound = backend.LoadSound(AssetId.New(), SoundBytes);
            backend.Play(sound, OneShot);
            device.ThrowOnVoiceState = true;

            backend.Update();

            Assert.Equal(0, backend.ActiveChannelCount);
        }

        DeleteDirectory(directory);
    }

    [Fact]
    public void UnloadSound_StopsOnlyThatSoundsVoices()
    {
        (MonoGameAudioBackend backend, FakeMonoGameAudioDevice device, string directory) = NewBackend(capacity: 4);
        using (backend)
        {
            SoundHandle unloaded = backend.LoadSound(AssetId.New(), SoundBytes);
            SoundHandle kept = backend.LoadSound(AssetId.New(), SoundBytes);

            backend.Play(unloaded, new AudioPlaybackOptions(maxInstances: 2));
            backend.Play(unloaded, new AudioPlaybackOptions(maxInstances: 2));
            backend.Play(kept, OneShot);
            Assert.Equal(3, backend.ActiveChannelCount);

            backend.UnloadSound(unloaded);

            Assert.Equal(1, backend.ActiveChannelCount);
            Assert.True(device.Sounds[0].Disposed);
            Assert.True(device.Voices[0].Disposed);
            Assert.True(device.Voices[1].Disposed);
            Assert.False(device.Voices[2].Disposed);
            Assert.False(device.Voices[2].Stopped);
            Assert.Single(device.Sounds, sound => !sound.Disposed);
        }

        DeleteDirectory(directory);
    }

    [Fact]
    public void Play_WhenVoiceCreationFails_ReleasesTheChannelAndDoesNotThrow()
    {
        (MonoGameAudioBackend backend, FakeMonoGameAudioDevice device, string directory) = NewBackend(capacity: 2);
        using (backend)
        {
            SoundHandle sound = backend.LoadSound(AssetId.New(), SoundBytes);
            device.ThrowOnCreateVoice = true;

            backend.Play(sound, OneShot);

            Assert.Equal(0, backend.ActiveChannelCount);

            device.ThrowOnCreateVoice = false;
            backend.Play(sound, OneShot);

            Assert.Equal(1, backend.ActiveChannelCount);
        }

        DeleteDirectory(directory);
    }

    [Fact]
    public void Play_WhenTheDeviceThrows_DoesNotThrowAndReleasesTheChannel()
    {
        (MonoGameAudioBackend backend, FakeMonoGameAudioDevice device, string directory) = NewBackend(capacity: 2);
        using (backend)
        {
            SoundHandle sound = backend.LoadSound(AssetId.New(), SoundBytes);
            device.ThrowOnPlay = true;

            backend.Play(sound, OneShot);

            Assert.Equal(0, backend.ActiveChannelCount);
            Assert.True(device.Voices[0].Disposed);
        }

        DeleteDirectory(directory);
    }

    [Fact]
    public void Play_WithTheSameSoundAlreadyAtItsCap_IsRefusedWithoutAllocating()
    {
        (MonoGameAudioBackend backend, FakeMonoGameAudioDevice device, string directory) = NewBackend(capacity: 2);
        using (backend)
        {
            SoundHandle sound = backend.LoadSound(AssetId.New(), SoundBytes);
            backend.Play(sound, OneShot);
            backend.Play(sound, OneShot);

            Assert.Equal(1, backend.ActiveChannelCount);
            Assert.Single(device.Sounds);
            Assert.Equal(1, device.Sounds[0].CreateVoiceCount);
        }

        DeleteDirectory(directory);
    }

    [Fact]
    public void Play_AfterAnEviction_ReusesTheChannelAndItsNewVoiceOnly()
    {
        (MonoGameAudioBackend backend, FakeMonoGameAudioDevice device, string directory) = NewBackend(capacity: 1);
        using (backend)
        {
            SoundHandle first = backend.LoadSound(AssetId.New(), SoundBytes);
            SoundHandle second = backend.LoadSound(AssetId.New(), SoundBytes);

            backend.Play(first, OneShot);
            backend.Play(second, OneShot);

            Assert.Equal(1, backend.ActiveChannelCount);
            Assert.Equal(2, device.Sounds.Count);
            Assert.Equal(1, device.Sounds[0].CreateVoiceCount);
            Assert.Equal(1, device.Sounds[1].CreateVoiceCount);
            Assert.True(device.Voices[0].Disposed);
            Assert.False(device.Voices[1].Disposed);
        }

        DeleteDirectory(directory);
    }

    [Fact]
    public void UnloadMusic_ForANeverPlayedTrack_DisposesItAndDeletesTheSpooledFile()
    {
        (MonoGameAudioBackend backend, FakeMonoGameAudioDevice device, string directory) = NewBackend();
        using (backend)
        {
            MusicHandle music = backend.LoadMusic(AssetId.New(), MusicBytes);
            FakeMonoGameMusic track = Assert.Single(device.Music);
            Assert.True(File.Exists(track.Path));

            backend.UnloadMusic(music);

            Assert.True(track.Disposed);
            Assert.False(File.Exists(track.Path));
            Assert.Equal(0, backend.LoadedMusicCount);
            Assert.Equal(0, device.StopMusicCount);
        }

        DeleteDirectory(directory);
    }

    [Fact]
    public void UnloadMusic_WhilePlaying_StopsThePlayerThenDisposesTheTrack()
    {
        (MonoGameAudioBackend backend, FakeMonoGameAudioDevice device, string directory) = NewBackend();
        using (backend)
        {
            MusicHandle music = backend.LoadMusic(AssetId.New(), MusicBytes);
            backend.PlayMusic(music, volume: 0.5f, loop: false);

            backend.UnloadMusic(music);

            Assert.Equal(1, device.StopMusicCount);
            Assert.True(device.Music[0].Disposed);
            Assert.False(File.Exists(device.Music[0].Path));
        }

        DeleteDirectory(directory);
    }

    [Fact]
    public void PlayMusic_ForwardsTheClampedVolumeAndLoop()
    {
        (MonoGameAudioBackend backend, FakeMonoGameAudioDevice device, string directory) = NewBackend();
        using (backend)
        {
            MusicHandle music = backend.LoadMusic(AssetId.New(), MusicBytes);
            backend.SetMasterVolume(0.5f);

            backend.PlayMusic(music, volume: 4f, loop: false);

            (FakeMonoGameMusic track, bool loop) = Assert.Single(device.MusicPlays);
            Assert.Same(device.Music[0], track);
            Assert.False(loop);
            Assert.Equal(0.5f, device.MusicVolume);
        }

        DeleteDirectory(directory);
    }

    [Fact]
    public void SetMasterVolume_ClampsAndFeedsBothTheMixAndTheMusicPlayer()
    {
        (MonoGameAudioBackend backend, FakeMonoGameAudioDevice device, string directory) = NewBackend();
        using (backend)
        {
            MusicHandle music = backend.LoadMusic(AssetId.New(), MusicBytes);
            backend.PlayMusic(music, volume: 0.5f, loop: true);

            backend.SetMasterVolume(3f);

            Assert.Equal(1f, device.MasterVolume);
            Assert.Equal(0.5f, device.MusicVolume);

            backend.SetMasterVolume(float.NaN);

            Assert.Equal(0f, device.MasterVolume);
            Assert.Equal(0f, device.MusicVolume);
        }

        DeleteDirectory(directory);
    }

    [Fact]
    public void StopAll_StopsVoicesAndMusicAndIsStateIdempotent()
    {
        (MonoGameAudioBackend backend, FakeMonoGameAudioDevice device, string directory) = NewBackend();
        using (backend)
        {
            SoundHandle sound = backend.LoadSound(AssetId.New(), SoundBytes);
            MusicHandle music = backend.LoadMusic(AssetId.New(), MusicBytes);
            backend.Play(sound, OneShot);
            backend.PlayMusic(music, volume: 1f, loop: true);

            backend.StopAll();
            backend.StopAll();

            Assert.Equal(0, backend.ActiveChannelCount);
            Assert.Equal(2, device.StopMusicCount);
            Assert.True(device.Voices[0].Disposed);
        }

        DeleteDirectory(directory);
    }

    [Fact]
    public void Dispose_DisposesEverythingAndIsIdempotent()
    {
        (MonoGameAudioBackend backend, FakeMonoGameAudioDevice device, string directory) = NewBackend();
        SoundHandle sound = backend.LoadSound(AssetId.New(), SoundBytes);
        MusicHandle music = backend.LoadMusic(AssetId.New(), MusicBytes);
        backend.Play(sound, OneShot);
        backend.PlayMusic(music, volume: 1f, loop: true);
        string path = device.Music[0].Path;

        backend.Dispose();
        backend.Dispose();

        Assert.Equal(0, backend.ActiveChannelCount);
        Assert.True(device.Sounds[0].Disposed);
        Assert.True(device.Music[0].Disposed);
        Assert.True(device.Voices[0].Disposed);
        Assert.False(File.Exists(path));
        Assert.Equal(1, device.DisposeCount);
    }

    [Fact]
    public void LoadMusic_WhenTheDeviceThrows_DoesNotLeaveASpooledFile()
    {
        (MonoGameAudioBackend backend, FakeMonoGameAudioDevice device, string directory) = NewBackend();
        using (backend)
        {
            device.ThrowOnMusicLoad = true;

            Assert.Throws<InvalidDataException>(() => backend.LoadMusic(AssetId.New(), MusicBytes));
            Assert.False(Directory.Exists(directory) && Directory.EnumerateFiles(directory).Any());
            Assert.Equal(0, backend.LoadedMusicCount);
        }

        DeleteDirectory(directory);
    }

    [Fact]
    public void ChannelCapacity_IsClampedToTheSafeMaximum()
    {
        var device = new FakeMonoGameAudioDevice();
        using var backend = new MonoGameAudioBackend(
            device,
            new MonoGameAudioOptions { ChannelCapacity = 10_000 });

        Assert.Equal(MonoGameAudioOptions.MaxChannelCapacity, backend.ChannelCapacity);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new MonoGameAudioBackend(device, new MonoGameAudioOptions { ChannelCapacity = 0 }));
    }

    [Fact]
    public void DeviceWork_OffTheOwnerThread_ThrowsAndLeavesTheBackendUntouched()
    {
        (MonoGameAudioBackend backend, FakeMonoGameAudioDevice device, string directory) = NewBackend();
        using (backend)
        {
            SoundHandle sound = backend.LoadSound(AssetId.New(), SoundBytes);

            Exception? playError = OnAnotherThread(() => backend.Play(sound, OneShot));
            Exception? loadError = OnAnotherThread(() => backend.LoadSound(AssetId.New(), SoundBytes));

            Assert.IsType<InvalidOperationException>(playError);
            Assert.IsType<InvalidOperationException>(loadError);
            Assert.Equal(0, backend.ActiveChannelCount);
            Assert.Single(device.Sounds);
        }

        DeleteDirectory(directory);
    }

    [Fact]
    public void Dispose_DeletesTheOwnedSpoolDirectory()
    {
        var device = new FakeMonoGameAudioDevice();
        var backend = new MonoGameAudioBackend(device);
        backend.LoadMusic(AssetId.New(), MusicBytes);
        string path = device.Music[0].Path;
        string? directory = Path.GetDirectoryName(path);
        Assert.True(File.Exists(path));

        backend.Dispose();

        Assert.False(File.Exists(path));
        Assert.False(Directory.Exists(directory));
    }

    private static (MonoGameAudioBackend Backend, FakeMonoGameAudioDevice Device, string Directory) NewBackend(
        int capacity = 4)
    {
        string directory = Path.Combine(Path.GetTempPath(), "crybits-audio-tests", Path.GetRandomFileName());
        var device = new FakeMonoGameAudioDevice();
        var backend = new MonoGameAudioBackend(
            device,
            new MonoGameAudioOptions
            {
                ChannelCapacity = capacity,
                MusicDirectory = directory,
            });

        return (backend, device, directory);
    }

    private static void DeleteDirectory(string directory)
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static Exception? OnAnotherThread(Action action)
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                captured = exception;
            }
        });

        thread.Start();
        thread.Join();
        return captured;
    }
}
