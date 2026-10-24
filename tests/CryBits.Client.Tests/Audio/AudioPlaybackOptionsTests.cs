using CryBits.Audio;

namespace CryBits.Client.Tests.Audio;

/// <summary>The playback-option clamping contract.</summary>
public sealed class AudioPlaybackOptionsTests
{
    [Fact]
    public void Default_IsFullVolumeCenteredOneShot()
    {
        var options = AudioPlaybackOptions.Default;

        Assert.Equal(1f, options.Volume);
        Assert.Equal(0f, options.Pan);
        Assert.Equal(0f, options.Pitch);
        Assert.False(options.Loop);
        Assert.Equal(1, options.MaxInstances);
    }

    [Fact]
    public void Constructor_ClampsVolumePanAndPitch()
    {
        var options = new AudioPlaybackOptions(volume: 1.5f, pan: -3f, pitch: 9f);

        Assert.Equal(1f, options.Volume);
        Assert.Equal(-1f, options.Pan);
        Assert.Equal(1f, options.Pitch);
    }

    [Fact]
    public void Constructor_ClampsNegativeVolumeToSilence()
    {
        var options = new AudioPlaybackOptions(volume: -0.5f);

        Assert.Equal(0f, options.Volume);
    }

    [Fact]
    public void Constructor_ReplacesNonFiniteValues()
    {
        var options = new AudioPlaybackOptions(
            volume: float.NaN,
            pan: float.PositiveInfinity,
            pitch: float.NegativeInfinity);

        Assert.Equal(0f, options.Volume);
        Assert.Equal(0f, options.Pan);
        Assert.Equal(0f, options.Pitch);
    }

    [Fact]
    public void MaxInstances_IsNeverBelowOne()
    {
        Assert.Equal(1, new AudioPlaybackOptions(maxInstances: 0).MaxInstances);
        Assert.Equal(1, new AudioPlaybackOptions(maxInstances: -7).MaxInstances);
        Assert.Equal(4, new AudioPlaybackOptions(maxInstances: 4).MaxInstances);
    }

    [Fact]
    public void Constructor_KeepsTheBoundaryValuesUnchanged()
    {
        var quiet = new AudioPlaybackOptions(volume: 0f, pan: -1f, pitch: -1f);
        var loud = new AudioPlaybackOptions(volume: 1f, pan: 1f, pitch: 1f);

        Assert.Equal(0f, quiet.Volume);
        Assert.Equal(-1f, quiet.Pan);
        Assert.Equal(-1f, quiet.Pitch);
        Assert.Equal(1f, loud.Volume);
        Assert.Equal(1f, loud.Pan);
        Assert.Equal(1f, loud.Pitch);
    }
}
