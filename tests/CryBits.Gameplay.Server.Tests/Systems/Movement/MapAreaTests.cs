using System.Collections.Immutable;
using CryBits.Content.Maps;
using CryBits.Contracts.Movement;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Maps;
using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Tests.Systems.Core;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Systems.Movement;

/// <summary>Covers rectangular map areas and event move routes.</summary>
public sealed class MapAreaTests
{
    private static WorldRect TileRectArea(TilePosition tile) =>
        new(tile.X * WorldUnits.PerTile, tile.Y * WorldUnits.PerTile, WorldUnits.PerTile, WorldUnits.PerTile);

    [Fact]
    public void A_warp_area_moves_a_player_inside_the_same_zone()
    {
        var areas = ImmutableArray.Create(
            new MapArea(
                1,
                MapAreaKind.Warp,
                TileRectArea(new TilePosition(2, 2)),
                warp: new WarpTarget(CoreSystemTestKit.Map, new TilePosition(5, 5), Direction.Down)
            )
        );
        var content = CoreSystemTestKit.NewContent(areas: areas);
        var zone = CoreSystemTestKit.NewZone(content, additional: [new MapAreaSystem()]);
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(2, 2));
        zone.World.Add(player, new MapAreaContact(0));

        zone.RunPhase(SystemPhase.Simulation, 1);

        var position = zone.World.Read<Position>(player);
        Assert.Equal(new TilePosition(5, 5), position.Tile);
        Assert.Equal(new MapAreaContact(1), zone.World.Read<MapAreaContact>(player));
    }

    [Fact]
    public void An_event_area_emits_once_on_entry()
    {
        var areas = ImmutableArray.Create(
            new MapArea(2, MapAreaKind.Event, TileRectArea(new TilePosition(2, 2)), trigger: "trap")
        );
        var content = CoreSystemTestKit.NewContent(areas: areas);
        var zone = CoreSystemTestKit.NewZone(content, additional: [new MapAreaSystem()]);
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(2, 2));
        zone.World.Add(player, new MapAreaContact(0));

        zone.RunPhase(SystemPhase.Simulation, 1);
        Assert.Equal("trap", Assert.Single(zone.Events<MapAreaEnteredEvent>().ToArray()).Trigger.ToString());

        zone.RunPhase(SystemPhase.Simulation, 2);
        Assert.Empty(zone.Events<MapAreaEnteredEvent>().ToArray());
    }

    [Fact]
    public void An_event_route_reaches_a_point_or_a_named_place()
    {
        var area = new MapArea(3, MapAreaKind.Safe, new WorldRect(256, 384, 128, 128), name: "market");
        var content = CoreSystemTestKit.NewContent(areas: [area]);
        var zone = CoreSystemTestKit.NewZone(content, withSystems: false);
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));

        Assert.True(
            EventRoutePlanner.RouteToPlace(content, zone.World, player, CoreSystemTestKit.Map, "market", out var point)
        );
        Assert.Equal(area.Rect.Center, point);
        Assert.True(zone.World.Read<PathFollow>(player).Active);
        Assert.Equal(point, zone.World.Read<PathFollow>(player).Waypoint);

        Assert.True(EventRoutePlanner.RouteToPoint(zone.World, player, new WorldPosition(400, 500)));
        Assert.Equal(new WorldPosition(400, 500), zone.World.Read<PathFollow>(player).Waypoint);
        Assert.False(
            EventRoutePlanner.RouteToPlace(content, zone.World, player, CoreSystemTestKit.Map, "missing", out _)
        );
    }
}
