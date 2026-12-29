using CryBits.Client.Audio;
using CryBits.Client.Combat;
using CryBits.Client.Events;
using CryBits.Client.Modules;
using CryBits.Client.Progression;
using CryBits.Client.Startup;
using CryBits.Content.Definitions.Combat;
using CryBits.Core.Ids;

namespace CryBits.Client.Tests.Audio;

public sealed class SoundTests
{
    private static readonly EntityKey Self = new(new Guid("11111111-1111-1111-1111-111111111111"));
    private static readonly EntityKey Other = new(new Guid("22222222-2222-2222-2222-222222222222"));
    private static readonly ClientModel Sounds = BuiltInWindows.Alone();

    [Fact]
    public void Events_name_their_sounds()
    {
        Assert.Equal("hit", Sounds.Cue(DamageRaised.Create(1, Self, Other, 3, false), Self));
        Assert.Equal("hurt", Sounds.Cue(DamageRaised.Create(1, Other, Self, 3, false), Self));
        Assert.Equal("death", Sounds.Cue(EntityDiedRaised.Create(1, Self, Other), Self));
        Assert.Null(Sounds.Cue(LevelUpRaised.Create(1, Other, 2), Self));
    }

    [Theory]
    [InlineData("click")]
    [InlineData("swing")]
    [InlineData("hit")]
    [InlineData("hurt")]
    [InlineData("kill")]
    [InlineData("pickup")]
    [InlineData("coin")]
    [InlineData("levelup")]
    [InlineData("death")]
    [InlineData("music")]
    public void The_client_ships_every_sound(string name) =>
        Assert.True(File.Exists(Path.Combine(StarterGameContentTests.SampleRoot(), "audio", name + ".wav")));

    [Fact]
    public void Ambient_and_music_switch_on_map_change_and_ignore_missing_assets()
    {
        var villageMusic = new AssetId(Guid.Parse("a7a50000-0000-4000-8000-000000000101"));
        var caveMusic = new AssetId(Guid.Parse("a7a50000-0000-4000-8000-000000000102"));
        var windAmbient = new AssetId(Guid.Parse("a7a50000-0000-4000-8000-000000000103"));
        var caveAmbient = new AssetId(Guid.Parse("a7a50000-0000-4000-8000-000000000104"));
        var rainSound = new AssetId(Guid.Parse("a7a50000-0000-4000-8000-000000000105"));
        var missing = new AssetId(Guid.Parse("a7a50000-0000-4000-8000-000000000199"));

        using var board = new SoundBoard(Path.Combine(Path.GetTempPath(), "nonexistent-crybits-audio"), 0f, _ => null);

        board.Music(villageMusic, MusicFade.Seconds);
        Assert.Equal(villageMusic, board.ActiveMusic);

        board.Ambient(windAmbient, rainSound, 1f, MusicFade.Seconds);
        Assert.Equal(windAmbient, board.ActiveAmbient);
        Assert.Equal(rainSound, board.ActiveWeatherSound);

        // Walking into the cave switches music and ambient, and clears weather sound indoors.
        board.Music(caveMusic, MusicFade.Seconds);
        board.Ambient(caveAmbient, null, 0f, MusicFade.Seconds);
        Assert.Equal(caveMusic, board.ActiveMusic);
        Assert.Equal(caveAmbient, board.ActiveAmbient);
        Assert.Null(board.ActiveWeatherSound);

        // Missing assets and focus/volume changes never throw.
        board.PlayAsset(missing, volume: 0.8f, pan: -0.5f, varyPitch: true);
        board.ApplyVolumes(0.8f, 0.5f, 0.7f, 0.4f, muted: false);
        Assert.Equal(0.4f, board.AmbientVolume, 3);

        board.SetActive(false);
        Assert.False(board.IsWindowActive);
        board.SetActive(true);
        Assert.True(board.IsWindowActive);
    }

    /// <summary>Every outcome that is not a plain hit has its own sound, for either side only.</summary>
    [Theory]
    [InlineData(HitOutcome.Miss, "miss")]
    [InlineData(HitOutcome.Dodge, "miss")]
    [InlineData(HitOutcome.Block, "block")]
    [InlineData(HitOutcome.Absorbed, "shield")]
    [InlineData(HitOutcome.Immune, "immune")]
    [InlineData(HitOutcome.Heal, "heal")]
    public void Each_outcome_has_its_own_sound(HitOutcome outcome, string cue)
    {
        var mine = DamageRaised.Create(1, Self, Other, 3, false, outcome);
        var theirs = DamageRaised.Create(1, Other, Other, 3, false, outcome);

        Assert.Equal(cue, Sounds.Cue(mine, Self));
        Assert.Null(Sounds.Cue(theirs, Self));
    }
}
