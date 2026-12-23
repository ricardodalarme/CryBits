using CryBits.Core.Math;
using CryBits.Rendering.Atmosphere;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;

namespace CryBits.Rendering.Tests.Atmosphere;

public sealed class LightFieldTests
{
    private const int Cell = WorldUnits.PerTile / 4;

    private static readonly WorldBounds View = new(0, 0, 27 * WorldUnits.PerTile, 15 * WorldUnits.PerTile);

    private static DrawQuad[] Night(int percent, params LightSource[] lights)
    {
        var builder = new DrawListBuilder();
        new LightField().Add(builder, View, Cell, LightField.Darkness(percent), lights, tick: 0);
        return [.. builder.Build().Items.OfType<DrawQuad>()];
    }

    private static byte AlphaAt(DrawQuad[] quads, int x, int y) =>
        quads.Where(q => x >= q.Destination.X && x < q.Destination.Right && y >= q.Destination.Y && y < q.Destination.Bottom)
            .Select(q => q.Color.A)
            .SingleOrDefault();

    private static LightSource Lamp(int tileX, int tileY, int radius = 4) => new(
        (tileX * WorldUnits.PerTile) + 512,
        (tileY * WorldUnits.PerTile) + 512,
        radius * WorldUnits.PerTile,
        LightSource.Warm,
        Flickers: false);

    [Fact]
    public void Daylight_draws_nothing() => Assert.Empty(Night(0, Lamp(3, 3)));

    [Fact]
    public void An_unlit_map_is_joined_into_one_rectangle_per_row_of_cells()
    {
        var quads = Night(100);

        Assert.Equal(15 * 4, quads.Length);
        Assert.All(quads, q => Assert.Equal(255, q.Color.A));
    }

    [Fact]
    public void A_light_opens_the_dark_and_fades_towards_its_edge()
    {
        var quads = Night(100, Lamp(8, 7));
        var y = (7 * WorldUnits.PerTile) + 512;

        var centre = AlphaAt(quads, (8 * WorldUnits.PerTile) + 512, y);
        var half = AlphaAt(quads, (11 * WorldUnits.PerTile) + 512, y);
        var outside = AlphaAt(quads, (20 * WorldUnits.PerTile) + 512, y);

        Assert.True(centre < half, $"{centre} < {half}");
        Assert.True(half < outside, $"{half} < {outside}");
        Assert.Equal(255, outside);
    }

    [Fact]
    public void A_hundred_lights_cost_a_small_part_of_a_frame()
    {
        var lights = Enumerable.Range(0, 100).Select(i => Lamp(i % 25, i / 7, 5) with { Flickers = true }).ToArray();
        var field = new LightField();
        var times = new List<double>();
        var quads = 0;
        for (var frame = 0; frame < 30; frame++)
        {
            var builder = new DrawListBuilder();
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            field.Add(builder, View, Cell, LightField.Darkness(90), lights, (ulong)frame);
            times.Add(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            quads = builder.Count;
        }

        times.Sort();
        TestContext.Current.TestOutputHelper?.WriteLine($"best {times[0]:F2} ms, {quads} rectangles");

        // A frame has 16 ms. The fastest frame is measured: the others include waiting for the rest of the tests.
        Assert.True(times[0] < 8, $"best {times[0]:F2} ms");
        Assert.True(quads < 6500, $"{quads} rectangles");
    }
}
