using CryBits.Content.Definitions;
using CryBits.Contracts.Movement;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Combat;
using CryBits.Gameplay.Server.Tests.Registration;

namespace CryBits.Gameplay.Server.Tests.Combat;

/// <summary>The target owner: one question per rule, with a named option where features differ.</summary>
public sealed class TargetingTests
{
    /// <summary>Help and harm rules differ by the feature that asks, and a shape checks the same map and floors.</summary>
    [Fact]
    public void Help_harm_and_shape_take_the_named_option_of_the_feature()
    {
        var zone = CoreSystemTestKit.NewZone(CoreSystemTestKit.NewContent(), withSystems: false);
        var first = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        var second = CoreSystemTestKit.AddPlayer(zone, 2, new TilePosition(2, 1));
        var npc = CoreSystemTestKit.AddNpc(zone, 3, new TilePosition(1, 2));
        var tick = zone.Context(1).Tick;

        Assert.True(Targeting.MayHelp(zone.World, first, second, null, HelpRule.SpellTarget));
        Assert.False(Targeting.MayHelp(zone.World, first, second, null, HelpRule.SpellArea));
        Assert.True(Targeting.MayHarm(zone.Content, zone.World, tick, first, npc, null, HarmRule.Swing, out _));
        Assert.False(Targeting.MayHarm(zone.Content, zone.World, tick, first, first, null, HarmRule.Swing, out _));

        var anchor = zone.World.Read<Position>(first);
        var target = zone.World.Read<Position>(second);
        Assert.True(
            Targeting.InShape(
                zone.Content,
                null,
                anchor,
                AreaShape.Circle,
                radiusTiles: 1,
                lengthTiles: 0,
                widthTiles: 0,
                heightTiles: 0,
                target,
                ShapeSight.Floors
            )
        );
        Assert.False(
            Targeting.InShape(
                zone.Content,
                null,
                anchor,
                AreaShape.Circle,
                radiusTiles: 0,
                lengthTiles: 0,
                widthTiles: 0,
                heightTiles: 0,
                target,
                ShapeSight.Floors
            )
        );
    }
}
