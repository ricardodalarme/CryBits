using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Rendering.Atmosphere;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;

namespace CryBits.Rendering.Tests.Atmosphere;

public sealed class WeatherFieldTests
{
    private static readonly WorldBounds View = new(1000, 2000, 427 * 8, 240 * 8);

    [Fact]
    public void Particles_AreTheSameAtTheSameMoment_AndMoveAfterIt()
    {
        var first = Draw(Rain(), seconds: 12.5, amount: 1);
        var again = Draw(Rain(), seconds: 12.5, amount: 1);
        var later = Draw(Rain(), seconds: 12.6, amount: 1);

        Assert.Equal(first, again);
        Assert.NotEqual(first, later);
    }

    [Fact]
    public void Particles_ThinOutAsTheWeatherFades()
    {
        var full = Draw(Rain(), seconds: 3, amount: 1).Length;

        Assert.Equal(full / 2, Draw(Rain(), seconds: 3, amount: 0.5f).Length);
        Assert.Empty(Draw(Rain(), seconds: 3, amount: 0));
    }

    [Fact]
    public void Particles_StayAroundTheView()
    {
        foreach (var quad in Draw(Rain(), seconds: 9999, amount: 1).OfType<DrawQuad>())
        {
            Assert.InRange(quad.Destination.X, View.X - 512, View.X + View.Width + 512);
            Assert.InRange(quad.Destination.Y, View.Y - 512, View.Y + View.Height + 512);
        }
    }

    [Fact]
    public void Lightning_FlashesAboutAsOftenAsAsked()
    {
        var flashes = new HashSet<long>();
        for (var tick = 0; tick < 60 * 30; tick++)
        {
            if (WeatherField.Lightning(6, tick / 30.0, out var flash) > 0)
            {
                flashes.Add(flash);
            }
        }

        Assert.InRange(flashes.Count, 5, 6);
        Assert.Equal(0f, WeatherField.Lightning(0, 12, out _));
    }

    [Fact]
    public void Lightning_NeverFlashesMoreThanThreeTimesInASecond()
    {
        for (var perMinute = 1; perMinute <= 30; perMinute++)
        {
            var rises = new Queue<int>();
            var before = 0f;
            for (var hundredth = 0; hundredth < 100 * 60 * 10; hundredth++)
            {
                var now = WeatherField.Lightning(perMinute, hundredth / 100.0, out _);
                if (now > before + 0.3f)
                {
                    rises.Enqueue(hundredth);
                    while (rises.Peek() <= hundredth - 100)
                    {
                        rises.Dequeue();
                    }

                    Assert.True(
                        rises.Count <= 3,
                        FormattableString.Invariant(
                            $"{perMinute} a minute flashes {rises.Count} times at {hundredth / 100.0} s."
                        )
                    );
                }

                before = now;
            }
        }
    }

    private static WeatherDefinition Rain() =>
        new()
        {
            Id = new ContentId<WeatherDefinition>(Guid.Parse("5eaa0000-0000-4000-8000-000000000001")),
            Name = new LocalizationKey("weather.rain.name"),
            Particles = 100,
            Length = 6,
            FallSpeed = 200,
        };

    private static ImmutableArray<DrawCommand> Draw(WeatherDefinition weather, double seconds, float amount)
    {
        var builder = new DrawListBuilder();
        WeatherField.AddParticles(builder, View, 8, weather, seconds, amount);
        return builder.Build().Items;
    }
}
