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
        quads
            .Where(q =>
                x >= q.Destination.X && x < q.Destination.Right && y >= q.Destination.Y && y < q.Destination.Bottom
            )
            .Select(q => q.Color.A)
            .SingleOrDefault();

    private static LightSource Lamp(int tileX, int tileY, int radius = 4) =>
        new(
            (tileX * WorldUnits.PerTile) + 512,
            (tileY * WorldUnits.PerTile) + 512,
            radius * WorldUnits.PerTile,
            LightSource.Warm,
            Flickers: false
        );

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

    // Time depends on the machine, so this holds what the time of a frame depends on: how many
    // rectangles are drawn, and that nothing but those rectangles is made anew.
    [Fact]
    public void A_hundred_lights_cost_a_small_part_of_a_frame()
    {
        var lights = Enumerable.Range(0, 100).Select(i => Lamp(i % 25, i / 7, 5) with { Flickers = true }).ToArray();
        var field = new LightField();
        var builder = new DrawListBuilder();
        var darkness = LightField.Darkness(90);
        void Frame()
        {
            builder.Clear();
            field.Add(builder, View, Cell, darkness, lights, tick: 7);
        }

        Frame();
        var before = GC.GetAllocatedBytesForCurrentThread();
        Frame();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        TestContext.Current.TestOutputHelper?.WriteLine($"{builder.Count} rectangles, {allocated} bytes");

        Assert.True(builder.Count < 6500, $"{builder.Count} rectangles");
        Assert.True(allocated <= builder.Count * 64, $"{allocated} bytes for {builder.Count} rectangles");
    }
}
