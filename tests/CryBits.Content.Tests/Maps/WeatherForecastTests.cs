using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Maps;

public sealed class WeatherForecastTests
{
    private static readonly MapEnvironment Sometimes = MapEnvironment.Default with
    {
        Weather = new ContentId<WeatherDefinition>(Guid.Parse("5eaa0000-0000-4000-8000-000000000001")),
        WeatherChance = 50,
    };

    [Fact]
    public void Falls_HoldsForAPeriod_AndFollowsTheChance()
    {
        var falling = 0;
        for (var period = 0; period < 1000; period++)
        {
            var start = (ulong)period * WeatherForecast.PeriodTicks;
            var first = WeatherForecast.Falls(MapTestData.MapId, Sometimes, start);

            Assert.Equal(
                first,
                WeatherForecast.Falls(MapTestData.MapId, Sometimes, start + WeatherForecast.PeriodTicks - 1)
            );
            falling += first ? 1 : 0;
        }

        Assert.InRange(falling, 420, 580);
    }

    [Fact]
    public void Falls_IsAlwaysOrNever_AtTheEndsOfTheChance()
    {
        for (ulong tick = 0; tick < 50 * WeatherForecast.PeriodTicks; tick += WeatherForecast.PeriodTicks)
        {
            Assert.True(WeatherForecast.Falls(MapTestData.MapId, Sometimes with { WeatherChance = 100 }, tick));
            Assert.False(WeatherForecast.Falls(MapTestData.MapId, Sometimes with { WeatherChance = 0 }, tick));
            Assert.False(WeatherForecast.Falls(MapTestData.MapId, MapEnvironment.Default, tick));
        }
    }
}
