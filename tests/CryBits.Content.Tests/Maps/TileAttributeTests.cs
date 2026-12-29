using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Maps.Tiles;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Tests.Maps;

/// <summary>Verifies the sparse tile attribute payload.</summary>
public sealed class TileAttributeTests
{
    /// <summary>The default attribute carries no payload.</summary>
    [Fact]
    public void Default_attribute_is_empty()
    {
        var attribute = new TileAttribute();

        Assert.True(attribute.IsEmpty);
        Assert.False(attribute.Blocked);
        Assert.Null(attribute.Warp);
        Assert.Null(attribute.Spawn);
        Assert.Equal(0, attribute.Light);
        Assert.Null(attribute.Trigger);
        Assert.Equal(new TileAttribute(), TileAttribute.Empty);
        Assert.True(TileAttribute.Empty.IsEmpty);
    }

    /// <summary>A blocked marker makes the attribute non-empty.</summary>
    [Fact]
    public void Blocked_marker_is_retained()
    {
        var attribute = new TileAttribute { Blocked = true };

        Assert.True(attribute.Blocked);
        Assert.False(attribute.IsEmpty);
    }

    /// <summary>Warp and spawn payloads are retained.</summary>
    [Fact]
    public void Warp_and_spawn_payloads_are_retained()
    {
        var target = new WarpTarget(
            new MapId(Guid.Parse("77777777-7777-7777-7777-777777777777")),
            new TilePosition(10, -2),
            Direction.Left
        );
        var spawn = new SpawnPoint(3, new TilePosition(4, 5), Direction.Up, SpawnKind.Npc);

        var attribute = new TileAttribute { Warp = target, Spawn = spawn };

        Assert.Equal(target, attribute.Warp);
        Assert.Equal(spawn, attribute.Spawn);
        Assert.False(attribute.IsEmpty);
    }

    /// <summary>Light and trigger payloads are retained.</summary>
    [Fact]
    public void Light_and_trigger_payloads_are_retained()
    {
        var attribute = new TileAttribute { Light = 7, Trigger = "map.lever" };

        Assert.Equal(7, attribute.Light);
        Assert.Equal("map.lever", attribute.Trigger);
        Assert.False(attribute.IsEmpty);
    }

    /// <summary>Negative light is rejected.</summary>
    [Fact]
    public void Negative_light_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TileAttribute { Light = -1 });
    }

    /// <summary>An empty trigger is normalized to the absence of a trigger.</summary>
    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void Empty_trigger_becomes_null(string? trigger)
    {
        var attribute = new TileAttribute { Trigger = trigger };

        Assert.Null(attribute.Trigger);
        Assert.True(attribute.IsEmpty);
    }

    /// <summary>Attributes compare by value.</summary>
    [Fact]
    public void Attributes_compare_by_value()
    {
        var first = new TileAttribute
        {
            Blocked = true,
            Light = 2,
            Trigger = "a",
        };
        var second = new TileAttribute
        {
            Blocked = true,
            Light = 2,
            Trigger = "a",
        };

        Assert.Equal(first, second);
        Assert.NotEqual(
            first,
            new TileAttribute
            {
                Blocked = true,
                Light = 3,
                Trigger = "a",
            }
        );
    }

    /// <summary>A default warp target is representable but is not an absence marker.</summary>
    [Fact]
    public void Default_warp_target_is_representable()
    {
        var target = default(WarpTarget);

        Assert.Equal(MapId.Empty, target.Map);
        Assert.Equal(TilePosition.Zero, target.Position);
        Assert.Equal(Direction.None, target.Facing);

        var attribute = new TileAttribute { Warp = target };

        Assert.True(attribute.Warp.HasValue);
        Assert.Equal(target, attribute.Warp.Value);
        Assert.False(attribute.IsEmpty);
    }
}
