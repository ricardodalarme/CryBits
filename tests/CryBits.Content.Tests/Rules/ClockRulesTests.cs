using CryBits.Content.Definitions.Shops;
using CryBits.Content.Localization;
using CryBits.Content.Rules;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Rules;

public sealed class ClockRulesTests
{
    private const int Hertz = 30;

    // A day of 24 minutes, so one game hour is one real minute.
    private static readonly ClockRules Clock = new()
    {
        DayMinutes = 24,
        StartHour = 8,
        DawnHour = 6,
        DuskHour = 19,
        NightDarkness = 80,
    };

    [Theory]
    [InlineData(0, 8 * 60)]
    [InlineData(Hertz, (8 * 60) + 1)]
    [InlineData(11 * 60 * Hertz, 19 * 60)]
    [InlineData(24 * 60 * Hertz, 8 * 60)]
    public void MinuteOfDay_FollowsTheWorldTick(int tick, int minute) =>
        Assert.Equal(minute, Clock.MinuteOfDay((ulong)tick, Hertz));

    [Theory]
    [InlineData(12 * 60, 0)]
    [InlineData(18 * 60, 0)]
    [InlineData((18 * 60) + 30, 40)]
    [InlineData(19 * 60, 80)]
    [InlineData(2 * 60, 80)]
    [InlineData(6 * 60, 80)]
    [InlineData((6 * 60) + 30, 40)]
    [InlineData(7 * 60, 0)]
    public void Darkness_ComesAtDusk_AndGoesAtDawn(int minute, int darkness) =>
        Assert.Equal(darkness, Clock.Darkness(minute));

    [Fact]
    public void NoClock_IsAlwaysDay()
    {
        ClockRules none = default;

        Assert.False(none.Runs);
        Assert.Equal(0, none.Darkness(none.MinuteOfDay(999_999, Hertz)));
        Assert.False(none.IsNight(0));
    }

    [Theory]
    [InlineData(8, 19, 8, true)]
    [InlineData(8, 19, 19, false)]
    [InlineData(20, 4, 23, true)]
    [InlineData(20, 4, 12, false)]
    [InlineData(0, 0, 3, true)]
    public void Shop_IsOpenBetweenItsHours(int open, int close, int hour, bool expected)
    {
        var shop = new ShopDefinition
        {
            Id = new ContentId<ShopDefinition>(Guid.Parse("5eaa0000-0000-4000-8000-000000000009")),
            Name = new LocalizationKey("shop.name"),
            OpenHour = open,
            CloseHour = close,
        };

        Assert.Equal(expected, shop.IsOpenAt(hour));
    }
}
