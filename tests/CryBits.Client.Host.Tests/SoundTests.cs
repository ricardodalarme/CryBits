using CryBits.Client.Runtime.Events;
using CryBits.Core.Ids;

namespace CryBits.Client.Host.Tests;

public sealed class SoundTests
{
    private static readonly EntityKey Self = new(new Guid("11111111-1111-1111-1111-111111111111"));
    private static readonly EntityKey Other = new(new Guid("22222222-2222-2222-2222-222222222222"));

    [Fact]
    public void Events_name_their_sounds()
    {
        Assert.Equal("hit", SoundBoard.Cue(ClientEvent.Damage(1, Self, Other, 3, false), Self));
        Assert.Equal("hurt", SoundBoard.Cue(ClientEvent.Damage(1, Other, Self, 3, false), Self));
        Assert.Equal("death", SoundBoard.Cue(ClientEvent.EntityDied(1, Self, Other), Self));
        Assert.Null(SoundBoard.Cue(ClientEvent.LevelUp(1, Other, 2), Self));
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
        Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "audio", name + ".wav")));
}
