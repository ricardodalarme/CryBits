using CryBits.Content.Tests;
using CryBits.Content.Assets;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using System.Buffers.Binary;

namespace CryBits.Content.Pipeline.Tests.Compiler;

/// <summary>WAV normalization and OGG pass-through tests.</summary>
public sealed class AudioTests
{
    /// <summary>A 22.05 kHz mono WAV is normalized to 16-bit 44.1 kHz PCM.</summary>
    [Fact]
    public void Compile_normalizes_wav_to_canonical_pcm()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var (bytes, result) = workspace.CompileToBytes();
        var assets = CompilerTestWorkspace.ReadAssets(bytes, result.SchemaHash);

        var sound = assets.Get(new AssetId(CompilerTestWorkspace.SoundAssetId));
        Assert.Equal(AssetKind.Sound, sound.Descriptor.Kind);
        Assert.NotNull(sound.Audio);
        var audio = sound.Audio!.Value;
        Assert.Equal(44100, audio.SampleRate);
        Assert.Equal(1, audio.Channels);
        Assert.Equal(16, audio.BitsPerSample);
        Assert.Equal(2204, audio.FrameCount);
        Assert.Equal(49, audio.DurationMs);
        Assert.Equal(0, audio.LoopStart);
        Assert.Equal(2204, audio.LoopEnd);

        Assert.False(sound.Blob.IsDefaultOrEmpty);
        var blob = sound.Blob.AsSpan();
        Assert.Equal("RIFF"u8.ToArray(), blob[..4].ToArray());
        Assert.Equal("WAVE"u8.ToArray(), blob[8..12].ToArray());
        Assert.Equal(44100u, BinaryPrimitives.ReadUInt32LittleEndian(blob[24..]));
        Assert.Equal(16, BinaryPrimitives.ReadUInt16LittleEndian(blob[34..]));
        Assert.Equal((uint)(audio.FrameCount * audio.Channels * sizeof(short)), BinaryPrimitives.ReadUInt32LittleEndian(blob[40..]));
        Assert.Equal(ContentHash.From(blob), sound.Descriptor.ContentHash);
    }

    /// <summary>OGG bytes are stored unchanged and hashed from the source.</summary>
    [Fact]
    public void Compile_passes_ogg_through()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var (bytes, result) = workspace.CompileToBytes();
        var assets = CompilerTestWorkspace.ReadAssets(bytes, result.SchemaHash);

        var source = workspace.Files.Assets["audio/theme.ogg"];
        var music = assets.Get(new AssetId(CompilerTestWorkspace.MusicAssetId));
        Assert.Equal(AssetKind.Music, music.Descriptor.Kind);
        Assert.Equal(source, music.Blob.ToArray());
        Assert.Equal(ContentHash.From(source), music.Descriptor.ContentHash);
        Assert.NotNull(music.Audio);
        Assert.Equal(44100, music.Audio!.Value.SampleRate);
        Assert.Equal(2, music.Audio.Value.Channels);
        Assert.Equal(1000, music.Audio.Value.DurationMs);
        Assert.Equal(44100, music.Audio.Value.FrameCount);
    }

    /// <summary>An OGG entry without declared metadata is a diagnostic.</summary>
    [Fact]
    public void Compile_reports_missing_ogg_metadata()
    {
        using var workspace = CompilerTestWorkspace.Create(
            static files => files.Authoring["assets.json"] =
                files.Authoring["assets.json"].Replace(
                    "\"sampleRate\": 44100,",
                    "\"unused\": 0,",
                    StringComparison.Ordinal));

        var result = workspace.Compile();

        Assert.False(result.Success);
        Assert.Contains(
            result.Diagnostics,
            static diagnostic => diagnostic.Code == "content.compile.audio-metadata");
    }
}
