using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Tests.Systems.Ai;
using CryBits.Gameplay.Server.Tests.Systems.Core;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Systems.Movement;

/// <summary>
/// A bridge from west to east on row 3, tiles 2 to 4, with stairs on tiles 1 and 5. The ground under tile 3
/// is a wall, so it is walked around on the ground and crossed on the bridge.
/// </summary>
public sealed class BridgeTests
{
    private static readonly GameRules Fighting = GameRules.Default with
    {
        FairPlay = new FairPlayRules { PlayersCanFight = true, ProtectionSeconds = 0 },
    };

    private static readonly byte East = Heading.Right.Value;
    private static readonly byte West = Heading.Left.Value;

    private static TileAttribute? Bridge(TilePosition tile) =>
        tile switch
        {
            { Y: 3, X: 1 or 5 } => new TileAttribute { Stairs = true },
            { Y: 3, X: >= 2 and <= 4 } => new TileAttribute { Bridge = true },
            _ => null,
        };

    private static CoreZone NewZone() =>
        CoreSystemTestKit.NewZone(
            CoreSystemTestKit.NewContent(Fighting, blocked: tile => tile is { X: 3, Y: 3 }, attributes: Bridge)
        );

    private static Position Walk(CoreZone zone, EntityHandle player, byte heading, int ticks, ref uint sequence)
    {
        for (var tick = 0; tick < ticks; tick++)
        {
            sequence++;
            zone.AddCommand(new MoveCommand(player, sequence, heading, MovementMode.Walk));
            zone.RunPhase(SystemPhase.Simulation, sequence);
        }

        return zone.World.Read<Position>(player);
    }

    [Fact]
    public void Stairs_lead_onto_the_bridge_over_the_wall_and_down_again()
    {
        var zone = NewZone();
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(0, 3));
        uint sequence = 0;
        var floors = new List<(int X, int Floor)>();

        while (zone.World.Read<Position>(player).Tile.X < 6 && sequence < 200)
        {
            var at = Walk(zone, player, East, 1, ref sequence);
            if (floors.Count == 0 || floors[^1].X != at.Tile.X)
            {
                floors.Add((at.Tile.X, at.Floor));
            }
        }

        Assert.Equal([(0, 0), (1, 0), (2, 1), (3, 1), (4, 1), (5, 0), (6, 0)], floors);

        // Back west: up the stairs and onto the bridge again.
        while (zone.World.Read<Position>(player).Tile.X > 3 && sequence < 400)
        {
            Walk(zone, player, West, 1, ref sequence);
        }

        Assert.Equal((3, 1), (zone.World.Read<Position>(player).Tile.X, zone.World.Read<Position>(player).Floor));
    }

    [Fact]
    public void Under_the_bridge_the_stairs_are_closed_and_the_floor_stays_the_ground()
    {
        var zone = NewZone();
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(2, 2));
        uint sequence = 0;

        // From the north, straight under the deck and out on the other side.
        while (zone.World.Read<Position>(player).Tile.Y < 4 && sequence < 200)
        {
            Assert.Equal(0, Walk(zone, player, Heading.Down.Value, 1, ref sequence).Floor);
        }

        Assert.Equal(4, zone.World.Read<Position>(player).Tile.Y);

        var standing = CoreSystemTestKit.AddPlayer(zone, 2, new TilePosition(2, 3));
        var stopped = Walk(zone, standing, West, 30, ref sequence);
        Assert.Equal((2, 0), (stopped.Tile.X, stopped.Floor));
    }

    [Fact]
    public void Nobody_on_a_bridge_edge_walks_off_it()
    {
        var zone = NewZone();
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(2, 3));
        Raise(zone, player);
        uint sequence = 0;

        var at = Walk(zone, player, Heading.Down.Value, 30, ref sequence);

        Assert.Equal((3, 1), (at.Tile.Y, at.Floor));
    }

    [Theory]
    [InlineData(false, true, CommandRejectionReason.NotVisible)]
    [InlineData(true, false, CommandRejectionReason.NotVisible)]
    [InlineData(true, true, null)]
    [InlineData(false, false, null)]
    public void Melee_reaches_only_its_own_floor(
        bool attackerRaised,
        bool targetRaised,
        CommandRejectionReason? expected
    )
    {
        var zone = NewZone();
        var alice = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(2, 3));
        // The same spot of ground under the deck: only the floor tells them apart.
        var bruna = CoreSystemTestKit.AddPlayer(zone, 2, new TilePosition(2, 3));

        if (attackerRaised)
        {
            Raise(zone, alice);
        }

        if (targetRaised)
        {
            Raise(zone, bruna);
        }

        var before = zone.World.Read<VitalPools>(bruna).Hp;
        zone.AddCommand(new PlayerCommand<Attack>(alice, 1, new Attack(bruna)));
        zone.RunPhase(SystemPhase.Simulation, 1000);

        var refused = zone.Events<CommandRejectedEvent>().ToArray();
        Assert.Equal(expected, refused.Length == 0 ? null : refused[0].Reason);
        if (expected is not null)
        {
            Assert.Equal(before, zone.World.Read<VitalPools>(bruna).Hp);
        }
    }

    [Fact]
    public void Who_stands_on_the_stairs_meets_both_floors()
    {
        var content = CoreSystemTestKit.NewContent(attributes: Bridge);
        var stairs = new Position(CoreSystemTestKit.Map, new TilePosition(1, 3).ToWorldCenter(), Direction.Right);
        var deck = new Position(
            CoreSystemTestKit.Map,
            new TilePosition(2, 3).ToWorldCenter(),
            Direction.Left,
            Floors.Raised
        );
        var ground = stairs with { World = new TilePosition(2, 4).ToWorldCenter() };

        Assert.True(Floors.Meet(content.Maps, stairs, deck));
        Assert.False(Floors.Meet(content.Maps, ground, deck));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_monster_below_does_not_notice_who_is_on_the_bridge(bool raised)
    {
        var zone = new AiZone(AiTestKit.NewContent(attributes: Bridge));
        var npc = AiTestKit.AddNpc(zone, 1, new TilePosition(3, 4), AiTestKit.AggressiveNpc);
        var player = AiTestKit.AddPlayer(zone, 2, new TilePosition(3, 3));
        if (raised)
        {
            using var write = zone.World.Write<Position>(player);
            write.Value = write.Value with { Floor = Floors.Raised };
        }

        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(raised ? EntityHandle.None : player, zone.World.Read<Aggro>(npc).Target);
    }

    [Fact]
    public void A_shot_from_the_stairs_flies_at_the_floor_it_is_aimed_at()
    {
        var maps = CoreSystemTestKit.NewContent(attributes: Bridge).Maps;
        var stairs = new Position(CoreSystemTestKit.Map, new TilePosition(1, 3).ToWorldCenter(), Direction.Right);
        var deck = new Position(
            CoreSystemTestKit.Map,
            new TilePosition(3, 3).ToWorldCenter(),
            Direction.Left,
            Floors.Raised
        );
        var ground = stairs with { World = new TilePosition(1, 5).ToWorldCenter() };

        Assert.Equal(Floors.Raised, Floors.OfShot(maps, stairs, deck, 1, 0));
        Assert.Equal(Floors.Ground, Floors.OfShot(maps, stairs, ground, 0, 1));
        Assert.Equal(Floors.Raised, Floors.OfShot(maps, stairs, null, 1, 0));
        Assert.Equal(Floors.Ground, Floors.OfShot(maps, stairs, null, -1, 0));
        Assert.Equal(Floors.Ground, Floors.OfShot(maps, ground, deck, 1, 0));
    }

    private static void Raise(CoreZone zone, EntityHandle player)
    {
        using var write = zone.World.Write<Position>(player);
        write.Value = write.Value with { Floor = Floors.Raised };
    }
}
