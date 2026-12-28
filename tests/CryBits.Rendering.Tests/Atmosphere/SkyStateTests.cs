using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Rendering.Atmosphere;

namespace CryBits.Rendering.Tests.Atmosphere;

public sealed class SkyStateTests
{
    private const double Frame = 1.0 / 60;

    [Fact]
    public void Time_KeepsRunningWhileNothingIsHeard()
    {
        var sky = new SkyState();
        sky.Advance(Frame, 300, 30);
        var start = sky.Seconds;

        for (var frame = 0; frame < 600; frame++)
        {
            sky.Advance(Frame, 300, 30);
        }

        Assert.Equal(start + 10, sky.Seconds, 3);
    }

    [Fact]
    public void Time_NeverGoesBack_AndAgreesWithTheServerAgain()
    {
        var sky = new SkyState();
        var before = 0.0;
        for (var frame = 0; frame < 1200; frame++)
        {
            // The server stalls for five seconds, then goes on from where it stalled.
            var tick =
                frame < 300 ? frame / 2
                : frame < 600 ? 150
                : 150 + ((frame - 600) / 2);
            sky.Advance(Frame, (ulong)(300 + tick), 30);

            Assert.True(sky.Seconds >= before);
            before = sky.Seconds;
        }

        Assert.InRange(sky.Seconds, (300 + 450) / 30.0 - 0.5, (300 + 450) / 30.0 + 0.5);
    }

    [Fact]
    public void Weather_FadesInAndOut_ButIsAlreadyThereOnArrival()
    {
        var sky = new SkyState();
        var map = new object();
        var rain = Weather(lightning: 0);

        sky.Turn(Frame, map, rain);
        Assert.Equal(1f, sky.Amount);

        sky.Turn(2, map, null);
        Assert.Equal(0.5f, sky.Amount);
        sky.Turn(2, map, null);
        Assert.Equal(0f, sky.Amount);
        sky.Turn(1, map, rain);
        Assert.Equal(0.25f, sky.Amount);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(30)]
    [InlineData(1000)]
    public void Lightning_StrikesAreNeverCloserThanASecond(int perMinute)
    {
        var sky = new SkyState();
        var map = new object();
        var storm = Weather(perMinute);
        var struck = new List<double>();
        var elapsed = 0.0;
        for (var frame = 0; frame < 60 * 120; frame++)
        {
            sky.Advance(Frame, (ulong)(frame / 2) + 1000, 30);
            sky.Turn(Frame, map, storm);
            elapsed += Frame;
            if (sky.TakeStrike())
            {
                struck.Add(elapsed);
            }
        }

        Assert.NotEmpty(struck);
        Assert.All(struck.Zip(struck.Skip(1)), pair => Assert.True(pair.Second - pair.First >= 1.1));
    }

    private static WeatherDefinition Weather(int lightning) =>
        new()
        {
            Id = new ContentId<WeatherDefinition>(Guid.Parse("5eaa0000-0000-4000-8000-000000000001")),
            Name = new LocalizationKey("weather.rain.name"),
            LightningPerMinute = lightning,
        };
}
