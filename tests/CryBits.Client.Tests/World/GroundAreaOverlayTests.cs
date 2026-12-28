using CryBits.Client.World;
using CryBits.Content.Definitions;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;

namespace CryBits.Client.Tests.World;

/// <summary>Verifies the ground warning overlay drawn for replicated areas.</summary>
public sealed class GroundAreaOverlayTests
{
    private static readonly MapId Map = new(Guid.Parse("11111111-2222-4333-8444-555555555555"));
    private static readonly ContentId<AreaDefinition> Definition = new(
        Guid.Parse("a2200000-0000-4000-8000-000000000001")
    );

    /// <summary>Each shape draws ground-layer commands and a runway bar.</summary>
    [Theory]
    [InlineData(AreaShape.Circle)]
    [InlineData(AreaShape.Line)]
    [InlineData(AreaShape.Cone)]
    [InlineData(AreaShape.Rectangle)]
    public void Every_shape_draws_ground_commands(AreaShape shape)
    {
        var list = new DrawListBuilder();
        var anchor = At(10_000, 10_000, Direction.Right);

        GroundAreaOverlay.Draw(list, anchor, Area(shape), friendly: false, nowTick: 20);

        DrawQuad[] quads = [.. list.Build().Items.OfType<DrawQuad>()];
        Assert.NotEmpty(quads);
        Assert.All(quads, quad => Assert.Equal(SceneLayers.GroundWarnings, quad.Layer));
    }

    /// <summary>A raised-floor warning draws above the fringe and below raised characters.</summary>
    [Fact]
    public void Raised_floor_warning_draws_above_the_fringe_and_below_characters()
    {
        var list = new DrawListBuilder();
        var anchor = At(10_000, 10_000, Direction.Down, floor: 1);

        GroundAreaOverlay.Draw(list, anchor, Area(AreaShape.Circle), friendly: false, nowTick: 20);

        DrawQuad[] quads = [.. list.Build().Items.OfType<DrawQuad>()];
        Assert.NotEmpty(quads);
        Assert.All(quads, quad => Assert.Equal(SceneLayers.RaisedWarnings, quad.Layer));
        Assert.True(SceneLayers.RaisedWarnings > SceneLayers.Fringe);
        Assert.True(SceneLayers.RaisedWarnings < SceneLayers.RaisedCharacters);
    }

    /// <summary>Friendly and enemy areas differ in colour and marker geometry.</summary>
    [Fact]
    public void Friendly_and_enemy_areas_look_different_without_colour()
    {
        var anchor = At(10_000, 10_000, Direction.Down);
        var friendly = new DrawListBuilder();
        var enemy = new DrawListBuilder();

        GroundAreaOverlay.Draw(friendly, anchor, Area(AreaShape.Circle), friendly: true, nowTick: 20);
        GroundAreaOverlay.Draw(enemy, anchor, Area(AreaShape.Circle), friendly: false, nowTick: 20);

        DrawQuad[] friendlyQuads = [.. friendly.Build().Items.OfType<DrawQuad>()];
        DrawQuad[] enemyQuads = [.. enemy.Build().Items.OfType<DrawQuad>()];

        Assert.NotEmpty(friendlyQuads);
        Assert.Equal(friendlyQuads.Length, enemyQuads.Length);
        Assert.NotEqual(friendlyQuads[0].Color, enemyQuads[0].Color);
        Assert.Contains(friendlyQuads, quad => quad.Color == new Rgba(205, 248, 255, 245));
        Assert.Contains(enemyQuads, quad => quad.Color == new Rgba(255, 232, 210, 250));
        Assert.NotEqual(
            [.. friendlyQuads.Select(static quad => quad.Destination)],
            [.. enemyQuads.Select(static quad => quad.Destination)]
        );
    }

    /// <summary>The enemy exclamation mark keeps a visible gap between its bar and dot.</summary>
    [Fact]
    public void Enemy_exclamation_mark_has_a_visible_gap()
    {
        var anchor = At(10_000, 10_000, Direction.Down);
        var list = new DrawListBuilder();

        GroundAreaOverlay.Draw(list, anchor, Area(AreaShape.Circle), friendly: false, nowTick: 20);

        DrawQuad[] marks =
        [
            .. list.Build().Items.OfType<DrawQuad>().Where(static quad => quad.Color == new Rgba(255, 232, 210, 250)),
        ];
        Assert.True(marks.Length >= 4);
        Assert.True(marks[0].Destination.Height > marks[0].Destination.Width);
        Assert.True(marks[1].Destination.Y - marks[0].Destination.Bottom >= 64f);
        Assert.True(marks[0].Destination.Width >= 96f);
    }

    /// <summary>The owner-scoped friendly list classifies own and party areas, never strangers or environment.</summary>
    [Fact]
    public void Friendly_classification_uses_the_owner_friendly_list()
    {
        var own = new EntityKey(Guid.Parse("10000000-0000-4000-8000-000000000001"));
        var party = new EntityKey(Guid.Parse("10000000-0000-4000-8000-000000000002"));
        var stranger = new EntityKey(Guid.Parse("10000000-0000-4000-8000-000000000003"));
        var friends = AreaFriends.Empty.With(own).With(party);

        Assert.True(GroundAreaOverlay.IsFriendly(friends, own));
        Assert.True(GroundAreaOverlay.IsFriendly(friends, party));
        Assert.False(GroundAreaOverlay.IsFriendly(friends, stranger));
        Assert.False(GroundAreaOverlay.IsFriendly(AreaFriends.Empty, own));

        var withoutParty = friends.Without(party);
        Assert.False(GroundAreaOverlay.IsFriendly(withoutParty, party));
        Assert.True(GroundAreaOverlay.IsFriendly(withoutParty, own));
    }

    /// <summary>The friendly list is bounded and only keeps the first 32 areas.</summary>
    [Fact]
    public void Friendly_list_keeps_at_most_32_areas()
    {
        var friends = AreaFriends.Empty;
        for (var index = 0; index < AreaFriends.Capacity + 4; index++)
        {
            friends = friends.With(new EntityKey(Guid.Parse($"20000000-0000-4000-8000-{index:D12}")));
        }

        Assert.Equal(AreaFriends.Capacity, friends.Count);
        Assert.True(
            GroundAreaOverlay.IsFriendly(friends, new EntityKey(Guid.Parse("20000000-0000-4000-8000-000000000000")))
        );
        Assert.False(
            GroundAreaOverlay.IsFriendly(friends, new EntityKey(Guid.Parse("20000000-0000-4000-8000-000000000032")))
        );
    }

    /// <summary>The runway bar gets shorter as the warning time passes.</summary>
    [Fact]
    public void Runway_shrinks_as_the_warning_time_passes()
    {
        var anchor = At(10_000, 10_000, Direction.Down);
        var area = Area(AreaShape.Circle) with { StartTick = 10, WarningUntilTick = 110 };

        double AreaAt(long tick)
        {
            var list = new DrawListBuilder();
            GroundAreaOverlay.Draw(list, anchor, area, friendly: false, nowTick: tick);
            double total = 0;
            foreach (var quad in list.Build().Items.OfType<DrawQuad>())
            {
                total += (double)quad.Destination.Width * quad.Destination.Height;
            }

            return total;
        }

        var start = AreaAt(10);
        var middle = AreaAt(60);
        var end = AreaAt(110);

        Assert.True(start > middle);
        Assert.True(middle > end);
    }

    /// <summary>A line or cone without a cardinal facing draws nothing.</summary>
    [Fact]
    public void Directional_shapes_without_a_cardinal_facing_draw_nothing()
    {
        var anchor = At(10_000, 10_000, Direction.None);
        var line = new DrawListBuilder();
        var cone = new DrawListBuilder();

        GroundAreaOverlay.Draw(line, anchor, Area(AreaShape.Line), friendly: false, nowTick: 20);
        GroundAreaOverlay.Draw(cone, anchor, Area(AreaShape.Cone), friendly: false, nowTick: 20);

        Assert.Empty(line.Build().Items);
        Assert.Empty(cone.Build().Items);
    }

    /// <summary>The drawn fill matches the server's shape samples, including the cone's circle cap.</summary>
    [Fact]
    public void Drawn_fill_matches_server_geometry_samples()
    {
        var anchor = At(10_000, 10_000, Direction.Right);
        const float Tile = WorldUnits.PerTile;

        CompareSamples(
            anchor,
            Area(AreaShape.Cone),
            [
                (0.25f, 0.30f),
                (0.25f, 0.50f),
                (0.50f, 0.80f),
                (0.50f, 0.95f),
                (0.75f, 0.60f),
                (0.75f, 0.80f),
                (0.90f, 0.20f),
                (0.90f, 0.50f),
                (1.05f, 0f),
            ],
            static (f, s) => (f * 3f * Tile, s * 3f * Tile)
        );
        CompareSamples(
            anchor,
            Area(AreaShape.Circle),
            [(1.2f, 1.2f), (0f, 1.5f), (1.8f, 1.3f), (2.2f, 0f)],
            static (x, y) => (x * Tile, y * Tile)
        );
        CompareSamples(anchor, Area(AreaShape.Rectangle), [(0.8f, 0.8f), (1.1f, 0f), (0f, 1.1f)], static (x, y) =>
            (x * Tile, y * Tile)
        );
        CompareSamples(
            anchor,
            Area(AreaShape.Line),
            [(2.5f, 0.8f), (3.1f, 0f), (-0.1f, 0f), (1f, 1.1f)],
            static (forward, side) => (forward * Tile, side * Tile)
        );
    }

    private static void CompareSamples(
        Position anchor,
        AreaView area,
        (float Forward, float Side)[] samples,
        Func<float, float, (float X, float Y)> offset
    )
    {
        var list = new DrawListBuilder();
        GroundAreaOverlay.Draw(list, anchor, area, friendly: false, nowTick: 20);
        DrawQuad[] fill = [.. list.Build().Items.OfType<DrawQuad>().Where(static quad => quad.Color.A == 62)];
        Assert.NotEmpty(fill);

        foreach (var sample in samples)
        {
            (var x, var y) = offset(sample.Forward, sample.Side);
            var target = new WorldPosition(anchor.World.X + (int)x, anchor.World.Y + (int)y);
            var expected = AreaGeometry.Contains(
                area.Shape,
                anchor,
                area.RadiusTiles,
                area.LengthTiles,
                area.WidthTiles,
                area.HeightTiles,
                target
            );
            var drawn = fill.Any(quad => Contains(quad.Destination, target.X, target.Y));
            Assert.True(
                expected == drawn,
                FormattableString.Invariant(
                    $"Shape {area.Shape} sample ({sample.Forward}, {sample.Side}) expected {expected}, drawn {drawn}."
                )
            );
        }
    }

    private static bool Contains(RectF rect, float x, float y) =>
        x >= rect.X && x <= rect.Right && y >= rect.Y && y <= rect.Bottom;

    private static Position At(int x, int y, Direction facing, int floor = 0) =>
        new(Map, new WorldPosition(x, y), facing, floor);

    private static AreaView Area(AreaShape shape) =>
        new(
            Definition,
            shape,
            RadiusTiles: 2,
            LengthTiles: 3,
            WidthTiles: 2,
            HeightTiles: 2,
            StartTick: 10,
            WarningUntilTick: 40,
            NextPulseTick: 70,
            PulseIntervalTicks: 30,
            PulsesLeft: 2,
            AreaTargets.Enemies
        );
}
