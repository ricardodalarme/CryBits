using CryBits.Audio;
using CryBits.Content.Assets;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;

namespace CryBits.Client.Tests.Audio;

/// <summary>The backend-agnostic audio engine contract.</summary>
public sealed class AudioEngineTests
{
    private static readonly AssetId Footstep = AssetId.New();
    private static readonly AssetId Theme = AssetId.New();

    [Fact]
    public void PlaySound_AfterActivation_ForwardsTheHandleAndOptions()
    {
        var backend = new FakeAudioBackend();
        using var engine = new AudioEngine(backend);
        AssetDescriptor sound = AudioTestContent.Sound(Footstep);
        engine.LoadContent(ContentRevision.New(), AudioTestContent.Catalog(sound), AudioTestContent.Source(sound));
        var options = new AudioPlaybackOptions(volume: 0.5f, pan: 0.25f, pitch: -0.5f, loop: true, maxInstances: 2);

        Assert.True(engine.PlaySound(Footstep, options));

        (SoundHandle handle, AudioPlaybackOptions played) = Assert.Single(backend.Plays);
        Assert.False(handle.IsNone);
        Assert.Equal(0.5f, played.Volume);
        Assert.Equal(0.25f, played.Pan);
        Assert.Equal(-0.5f, played.Pitch);
        Assert.True(played.Loop);
        Assert.Equal(2, played.MaxInstances);
    }

    [Fact]
    public void PlaySound_WithDefaultOptions_PlaysOneShotAtFullVolume()
    {
        var backend = new FakeAudioBackend();
        using var engine = new AudioEngine(backend);
        AssetDescriptor sound = AudioTestContent.Sound(Footstep);
        engine.LoadContent(ContentRevision.New(), AudioTestContent.Catalog(sound), AudioTestContent.Source(sound));

        engine.PlaySound(Footstep);

        AudioPlaybackOptions played = Assert.Single(backend.Plays).Options;
        Assert.Equal(1f, played.Volume);
        Assert.False(played.Loop);
    }

    [Fact]
    public void PlaySound_ForAnUnknownAsset_IsSilentAndReportsOnce()
    {
        var backend = new FakeAudioBackend();
        var diagnostics = new CollectingAudioDiagnostics();
        using var engine = new AudioEngine(backend, diagnostics);
        AssetId missing = AssetId.New();

        Assert.False(engine.PlaySound(missing));
        Assert.False(engine.PlaySound(missing));
        Assert.Empty(backend.Plays);

        Diagnostic diagnostic = Assert.Single(diagnostics.Items);
        Assert.Equal(AudioDiagnosticCodes.UnloadedSound, diagnostic.Code);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
    }

    [Fact]
    public void PlaySound_ForTheSameMissingAsset_ReportsOnlyOnce()
    {
        var diagnostics = new CollectingAudioDiagnostics();
        using var engine = new AudioEngine(new FakeAudioBackend(), diagnostics);
        AssetId missing = AssetId.New();

        engine.PlaySound(missing);
        engine.PlaySound(missing);

        Assert.Single(diagnostics.Items);
    }

    [Fact]
    public void PlayMusic_ForwardsTheClampedVolumeAndLoop()
    {
        var backend = new FakeAudioBackend();
        using var engine = new AudioEngine(backend);
        AssetDescriptor music = AudioTestContent.Music(Theme);
        engine.LoadContent(ContentRevision.New(), AudioTestContent.Catalog(music), AudioTestContent.Source(music));

        Assert.True(engine.PlayMusic(Theme, volume: 4f, loop: false));

        (MusicHandle handle, float volume, bool loop) = Assert.Single(backend.MusicPlays);
        Assert.False(handle.IsNone);
        Assert.Equal(1f, volume);
        Assert.False(loop);
    }

    [Fact]
    public void PlayMusic_ForAnUnknownAsset_IsSilentAndReports()
    {
        var backend = new FakeAudioBackend();
        var diagnostics = new CollectingAudioDiagnostics();
        using var engine = new AudioEngine(backend, diagnostics);

        Assert.False(engine.PlayMusic(Theme));

        Assert.Empty(backend.MusicPlays);
        Assert.Equal(AudioDiagnosticCodes.UnloadedMusic, Assert.Single(diagnostics.Items).Code);
    }

    [Fact]
    public void LoadContent_LoadsOnlySoundAndMusicKinds()
    {
        var backend = new FakeAudioBackend();
        using var engine = new AudioEngine(backend);
        AssetDescriptor sound = AudioTestContent.Sound(Footstep);
        AssetDescriptor music = AudioTestContent.Music(Theme);
        AssetDescriptor texture = AudioTestContent.Texture(AssetId.New());

        AudioContentLoadResult result = engine.LoadContent(
            ContentRevision.New(),
            AudioTestContent.Catalog(sound, music, texture),
            AudioTestContent.Source(sound, music));

        Assert.Equal(2, result.Loaded);
        Assert.Equal(0, result.Reused);
        Assert.Equal(0, result.Missing);
        Assert.Equal(1, engine.LoadedSoundCount);
        Assert.Equal(1, engine.LoadedMusicCount);
        Assert.Single(backend.LoadedSounds);
        Assert.Single(backend.LoadedMusic);
    }

    [Fact]
    public void LoadContent_WithAnAbsentAsset_ReportsAndKeepsTheRest()
    {
        var backend = new FakeAudioBackend();
        var diagnostics = new CollectingAudioDiagnostics();
        using var engine = new AudioEngine(backend, diagnostics);
        AssetDescriptor present = AudioTestContent.Sound(Footstep);
        AssetDescriptor absent = AudioTestContent.Sound(AssetId.New());

        AudioContentLoadResult result = engine.LoadContent(
            ContentRevision.New(),
            AudioTestContent.Catalog(present, absent),
            AudioTestContent.Source(present));

        Assert.Equal(1, result.Loaded);
        Assert.Equal(1, result.Missing);
        Assert.Equal(AudioDiagnosticCodes.MissingAsset, Assert.Single(diagnostics.Items).Code);
        Assert.True(engine.PlaySound(Footstep));
    }

    [Fact]
    public void LoadContent_WhenTheBackendThrows_ReportsAndStaysSilent()
    {
        var backend = new FakeAudioBackend { ThrowOnLoad = true };
        var diagnostics = new CollectingAudioDiagnostics();
        using var engine = new AudioEngine(backend, diagnostics);
        AssetDescriptor sound = AudioTestContent.Sound(Footstep);

        AudioContentLoadResult result = engine.LoadContent(
            ContentRevision.New(),
            AudioTestContent.Catalog(sound),
            AudioTestContent.Source(sound));

        Assert.Equal(0, result.Loaded);
        Assert.Equal(1, result.Missing);
        Assert.Equal(AudioDiagnosticCodes.UndecodableAsset, Assert.Single(diagnostics.Items).Code);
        Assert.False(engine.PlaySound(Footstep));
    }

    [Fact]
    public void LoadContent_WhenTheBackendRefusesTheHandle_ReportsAndStaysSilent()
    {
        var backend = new FakeAudioBackend { RefuseLoad = true };
        var diagnostics = new CollectingAudioDiagnostics();
        using var engine = new AudioEngine(backend, diagnostics);
        AssetDescriptor sound = AudioTestContent.Sound(Footstep);

        AudioContentLoadResult result = engine.LoadContent(
            ContentRevision.New(),
            AudioTestContent.Catalog(sound),
            AudioTestContent.Source(sound));

        Assert.Equal(0, result.Loaded);
        Assert.Equal(1, result.Missing);
        Assert.Equal(AudioDiagnosticCodes.UndecodableAsset, Assert.Single(diagnostics.Items).Code);
    }

    [Fact]
    public void LoadContent_WithAnEmptyPayload_ReportsTheAsset()
    {
        var diagnostics = new CollectingAudioDiagnostics();
        using var engine = new AudioEngine(new FakeAudioBackend(), diagnostics);
        AssetDescriptor sound = AudioTestContent.Sound(Footstep);
        var source = new FakeAudioAssetSource();
        source.Set(Footstep, []);

        AudioContentLoadResult result = engine.LoadContent(
            ContentRevision.New(),
            AudioTestContent.Catalog(sound),
            source);

        Assert.Equal(1, result.Missing);
        Assert.Equal(AudioDiagnosticCodes.UnreadableAsset, Assert.Single(diagnostics.Items).Code);
    }

    [Fact]
    public void LoadContent_WhenAnAssetIsUnchanged_ReusesItsHandleAndPlayback()
    {
        var backend = new FakeAudioBackend();
        using var engine = new AudioEngine(backend);
        AssetDescriptor sound = AudioTestContent.Sound(Footstep);
        AssetCatalog catalog = AudioTestContent.Catalog(sound);
        FakeAudioAssetSource source = AudioTestContent.Source(sound);

        engine.LoadContent(ContentRevision.New(), catalog, source);
        engine.PlaySound(Footstep);
        SoundHandle before = Assert.Single(backend.Plays).Handle;

        AudioContentLoadResult second = engine.LoadContent(ContentRevision.New(), catalog, source);

        Assert.Equal(1, second.Reused);
        Assert.Equal(0, second.Loaded);
        Assert.Empty(backend.UnloadedSounds);
        engine.PlaySound(Footstep);
        Assert.Equal(before, backend.Plays[^1].Handle);
    }

    [Fact]
    public void LoadContent_WhenAnAssetChanges_UnloadsTheOldHandle()
    {
        var backend = new FakeAudioBackend();
        using var engine = new AudioEngine(backend);
        AssetDescriptor first = AudioTestContent.Sound(Footstep, "first");
        AssetDescriptor second = AudioTestContent.Sound(Footstep, "second");

        engine.LoadContent(ContentRevision.New(), AudioTestContent.Catalog(first), AudioTestContent.Source(first));
        AudioContentLoadResult result = engine.LoadContent(
            ContentRevision.New(),
            AudioTestContent.Catalog(second),
            AudioTestContent.Source(second));

        Assert.Equal(1, result.Loaded);
        Assert.Equal(1, result.Unloaded);
        SoundHandle unloaded = Assert.Single(backend.UnloadedSounds);
        Assert.Equal(1, unloaded.Value);
        Assert.True(engine.PlaySound(Footstep));
        Assert.Equal(2, backend.Plays[^1].Handle.Value);
    }

    [Fact]
    public void LoadContent_WhenAnAssetIsRemoved_UnloadsItAndItsMusic()
    {
        var backend = new FakeAudioBackend();
        using var engine = new AudioEngine(backend);
        AssetDescriptor sound = AudioTestContent.Sound(Footstep);
        AssetDescriptor music = AudioTestContent.Music(Theme);
        engine.LoadContent(
            ContentRevision.New(),
            AudioTestContent.Catalog(sound, music),
            AudioTestContent.Source(sound, music));

        AudioContentLoadResult removed = engine.LoadContent(
            ContentRevision.New(),
            AssetTestContent.EmptyCatalog,
            AudioTestContent.Source());

        Assert.Equal(2, removed.Unloaded);
        Assert.Single(backend.UnloadedSounds);
        Assert.Single(backend.UnloadedMusic);
        Assert.Equal(0, engine.LoadedSoundCount);
        Assert.Equal(0, engine.LoadedMusicCount);
    }

    [Fact]
    public async Task LoadContentAsync_ActivatesTheRevisionOffThread()
    {
        var backend = new FakeAudioBackend();
        using var engine = new AudioEngine(backend);
        AssetDescriptor sound = AudioTestContent.Sound(Footstep);
        ContentRevision revision = ContentRevision.New();

        AudioContentLoadResult result = await engine.LoadContentAsync(
            revision,
            AudioTestContent.Catalog(sound),
            AudioTestContent.Source(sound),
            TestContext.Current.CancellationToken);

        Assert.Equal(1, result.Loaded);
        Assert.Equal(revision, result.Revision);
        Assert.Equal(revision, engine.Revision);
        Assert.True(engine.PlaySound(Footstep));
    }

    [Fact]
    public void SetMasterVolume_ClampsAndForwards()
    {
        var backend = new FakeAudioBackend();
        using var engine = new AudioEngine(backend);

        engine.SetMasterVolume(3f);
        Assert.Equal(1f, backend.MasterVolume);
        Assert.Equal(1f, engine.MasterVolume);

        engine.SetMasterVolume(float.NaN);
        Assert.Equal(0f, backend.MasterVolume);
        Assert.Equal(0f, engine.MasterVolume);

        engine.SetMasterVolume(0.35f);
        Assert.Equal(0.35f, backend.MasterVolume);
    }

    [Fact]
    public void StopPlaybackAndUpdate_ForwardToTheBackend()
    {
        var backend = new FakeAudioBackend();
        using var engine = new AudioEngine(backend);

        engine.StopMusic();
        engine.StopAll();
        engine.Update();

        Assert.Equal(1, backend.StopMusicCount);
        Assert.Equal(1, backend.StopAllCount);
        Assert.Equal(1, backend.UpdateCount);
    }

    [Fact]
    public void Dispose_UnloadsEveryAssetAndDisposesTheBackendOnce()
    {
        var backend = new FakeAudioBackend();
        var engine = new AudioEngine(backend);
        AssetDescriptor sound = AudioTestContent.Sound(Footstep);
        AssetDescriptor music = AudioTestContent.Music(Theme);
        engine.LoadContent(
            ContentRevision.New(),
            AudioTestContent.Catalog(sound, music),
            AudioTestContent.Source(sound, music));

        engine.Dispose();
        engine.Dispose();

        Assert.Single(backend.UnloadedSounds);
        Assert.Single(backend.UnloadedMusic);
        Assert.Equal(1, backend.DisposeCount);
        Assert.True(engine.IsDisposed);
    }

    [Fact]
    public void PlayAfterDispose_IsSilent()
    {
        var backend = new FakeAudioBackend();
        var engine = new AudioEngine(backend);
        AssetDescriptor sound = AudioTestContent.Sound(Footstep);
        engine.LoadContent(ContentRevision.New(), AudioTestContent.Catalog(sound), AudioTestContent.Source(sound));
        engine.Dispose();

        Assert.False(engine.PlaySound(Footstep));
        Assert.False(engine.PlayMusic(Theme));
        Assert.Empty(backend.Plays);
    }

    [Fact]
    public void LoadContent_RequiresANonEmptyRevision()
    {
        using var engine = new AudioEngine(new FakeAudioBackend());

        Assert.Throws<ArgumentException>(() =>
            engine.LoadContent(ContentRevision.Empty, AssetTestContent.EmptyCatalog, AudioTestContent.Source()));
    }
}

/// <summary>Shared empty content values.</summary>
internal static class AssetTestContent
{
    public static AssetCatalog EmptyCatalog { get; } = new([]);
}
