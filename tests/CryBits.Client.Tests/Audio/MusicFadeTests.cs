using CryBits.Client.Audio;
using CryBits.Core.Ids;

namespace CryBits.Client.Tests.Audio;

public sealed class MusicFadeTests
{
    private static readonly AssetId Cave = new(new Guid("33333333-3333-3333-3333-333333333333"));

    [Fact]
    public void A_new_track_starts_after_the_old_one_faded_out()
    {
        var fade = new MusicFade();
        fade.Want(Cave);

        Assert.False(fade.Advance(MusicFade.Seconds / 2));
        Assert.Null(fade.Track);
        Assert.Equal(0.5f, fade.Level);

        Assert.True(fade.Advance(MusicFade.Seconds / 2));
        Assert.Equal(Cave, fade.Track);
        Assert.Equal(0f, fade.Level);

        Assert.False(fade.Advance(MusicFade.Seconds));
        Assert.Equal(1f, fade.Level);
    }

    [Fact]
    public void Turning_back_before_the_switch_keeps_the_same_track()
    {
        var fade = new MusicFade();
        fade.Want(Cave);
        fade.Advance(MusicFade.Seconds / 2);

        fade.Want(null);

        Assert.False(fade.Advance(MusicFade.Seconds));
        Assert.Null(fade.Track);
        Assert.Equal(1f, fade.Level);
    }
}
