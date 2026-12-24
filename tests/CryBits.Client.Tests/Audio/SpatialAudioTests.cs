using CryBits.Client.Audio;
using CryBits.Core.Math;

namespace CryBits.Client.Tests.Audio;

public sealed class SpatialAudioTests
{
    [Fact]
    public void Attenuate_is_full_and_centered_at_the_listener()
    {
        SpatialAudio.Attenuate(5000, 5000, 5000, 5000, out float volume, out float pan);

        Assert.Equal(1f, volume);
        Assert.Equal(0f, pan);
    }

    [Fact]
    public void Attenuate_fades_with_distance_and_silences_past_max_hearing()
    {
        int mid = 5000 + (7 * WorldUnits.PerTile);
        SpatialAudio.Attenuate(mid, 5000, 5000, 5000, out float midVol, out float midPan);
        Assert.InRange(midVol, 0.4f, 0.65f);
        Assert.True(midPan > 0.5f);

        int far = 5000 + (SpatialAudio.MaxHearingTiles * WorldUnits.PerTile);
        SpatialAudio.Attenuate(far, 5000, 5000, 5000, out float farVol, out float farPan);
        Assert.Equal(0f, farVol);
        Assert.Equal(1f, farPan);
    }

    [Fact]
    public void Attenuate_pans_left_for_negative_offset_and_clamps_to_unit_range()
    {
        int left = 5000 - (12 * WorldUnits.PerTile);
        SpatialAudio.Attenuate(left, 5000, 5000, 5000, out _, out float pan);
        Assert.Equal(-1f, pan);
    }

    [Fact]
    public void PitchVariation_stays_within_spread_and_varies()
    {
        var values = new HashSet<float>();
        for (uint i = 1; i <= 20; i++)
        {
            float pitch = SpatialAudio.PitchVariation(i, spread: 0.08f);
            Assert.InRange(pitch, -0.08f, 0.08f);
            values.Add(pitch);
        }

        Assert.True(values.Count > 10);
        Assert.Equal(0f, SpatialAudio.PitchVariation(1, spread: 0f));
    }
}
