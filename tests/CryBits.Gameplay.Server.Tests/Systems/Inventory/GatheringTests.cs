using CryBits.Contracts.Common;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Contracts.Movement;
using CryBits.Gameplay.Server.Tests.Systems.Core;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Gathering;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Professions;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Systems.Inventory;

/// <summary>Gathering: time passes, then items arrive and the spot wears, or neither happens.</summary>
public sealed class GatheringTests
{
    private static readonly TilePosition Tile = new(5, 5);
    private static readonly TilePosition Ahead = new(6, 5);

    /// <summary>A spot gives until it is empty, and again once it is back.</summary>
    [Fact]
    public void A_spot_gives_until_empty_and_comes_back()
    {
        var (zone, player, vein) = AtVein();

        Use(zone, player, vein, 1);
        Run(zone, 2, 3);
        Assert.Equal(0, Rocks(zone, player));
        Run(zone, 4, 7);
        Assert.Equal(2, Rocks(zone, player));
        Assert.True(zone.World.Read<ProfessionBook>(player).Experience(InventoryTestKit.Craft) > 10);
        zone.RunPhase(SystemPhase.Simulation, 8);
        Assert.Equal(CommandRejectionReason.SpotEmpty, Refusal(zone));
        Assert.False(zone.World.Read<GatheringJob>(player).IsWorking);

        Use(zone, player, vein, 9);
        Assert.Equal(CommandRejectionReason.SpotEmpty, Refusal(zone));

        Run(zone, 10, 37);
        Use(zone, player, vein, 38);
        Run(zone, 39, 41);
        Assert.Equal(3, Rocks(zone, player));
    }

    /// <summary>Whoever started first has the spot; the other is told so and gets nothing.</summary>
    [Fact]
    public void Only_one_player_gathers_from_a_spot_at_a_time()
    {
        var (zone, first, vein) = AtVein();
        var second = zone.AddPlayer(3, Tile);

        Talk(zone, first, vein);
        Talk(zone, second, vein);
        zone.RunPhase(SystemPhase.Simulation, 1);

        var refused = Assert.Single(zone.Events<CommandRejectedEvent>().ToArray());
        Assert.Equal((second, CommandRejectionReason.SpotInUse), (refused.Actor, refused.Reason));
        Run(zone, 2, 8);
        Assert.Equal(2, Rocks(zone, first));
        Assert.Equal(0, Rocks(zone, second));
    }

    /// <summary>A bag with no room keeps the spot as it was.</summary>
    [Fact]
    public void A_full_bag_takes_nothing_from_the_spot()
    {
        var (zone, player, vein) = AtVein(InventoryTestKit.Full(InventoryTestKit.Sword));

        Use(zone, player, vein, 1);
        Run(zone, 2, 4);

        Assert.Equal(CommandRejectionReason.InventoryFull, Refusal(zone));
        Assert.False(zone.World.Has<GatheringNode>(vein));
        Assert.False(zone.World.Read<GatheringJob>(player).IsWorking);
    }

    /// <summary>Moving ends it with nothing, and says why.</summary>
    [Fact]
    public void Moving_ends_it()
    {
        var (zone, player, vein) = AtVein();
        Use(zone, player, vein, 1);
        var position = zone.World.Read<Position>(player);
        using (var write = zone.World.Write<Position>(player))
        {
            write.Value = position with { World = new TilePosition(4, 5).ToWorldCenter() };
        }

        zone.RunPhase(SystemPhase.Simulation, 2);

        Assert.Equal(CommandRejectionReason.Moved, Refusal(zone));
        Assert.False(zone.World.Read<GatheringJob>(player).IsWorking);
        Assert.Equal(0, Rocks(zone, player));
    }

    /// <summary>A hit that lands after gathering ran, in the tick it started, still ends it.</summary>
    [Fact]
    public void A_hit_in_the_starting_tick_ends_it()
    {
        var (zone, player, vein) = AtVein();
        Use(zone, player, vein, 1);
        var attack = zone.World.Read<AttackState>(player);
        using (var write = zone.World.Write<AttackState>(player))
        {
            write.Value = attack with { LastHitTick = 1 };
        }

        zone.RunPhase(SystemPhase.Simulation, 2);

        Assert.Equal(CommandRejectionReason.Attacked, Refusal(zone));
        Assert.False(zone.World.Read<GatheringJob>(player).IsWorking);
    }

    /// <summary>A spot that needs a tool refuses bare hands and accepts whoever carries it.</summary>
    [Fact]
    public void The_tool_must_be_at_hand()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var bare = zone.AddPlayer(1, Tile);
        var seam = zone.AddNpc(2, Ahead, InventoryTestKit.Seam);

        Use(zone, bare, seam, 1);
        Assert.Equal(CommandRejectionReason.MissingTool, Refusal(zone));

        var armed = zone.AddPlayer(3, Tile, inventory: InventoryTestKit.Inventory((InventoryTestKit.Sword, 1)));
        Use(zone, armed, seam, 2);
        Assert.True(zone.World.Read<GatheringJob>(armed).IsWorking);
    }

    /// <summary>The loot table is rolled on top of what the spot always gives.</summary>
    [Fact]
    public void The_loot_table_is_rolled_too()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var player = zone.AddPlayer(1, Tile, inventory: InventoryTestKit.Inventory((InventoryTestKit.Sword, 1)));
        var seam = zone.AddNpc(2, Ahead, InventoryTestKit.Seam);

        Use(zone, player, seam, 1);
        Run(zone, 2, 4);

        var bag = zone.World.Read<InventoryState>(player);
        Assert.Equal(new ItemStack(InventoryTestKit.Rock, 1), bag.GetSlot(1));
        Assert.Equal(new ItemStack(InventoryTestKit.Gold, 1), bag.GetSlot(2));
    }

    /// <summary>A player who is gone leaves the spot to the next one, unworn.</summary>
    [Fact]
    public void Whoever_disconnects_frees_the_spot()
    {
        var (zone, first, vein) = AtVein();
        var second = zone.AddPlayer(3, Tile);
        Use(zone, first, vein, 1);

        zone.World.Destroy(first);
        Use(zone, second, vein, 2);

        Assert.True(zone.World.Read<GatheringJob>(second).IsWorking);
        Assert.False(zone.World.Has<GatheringNode>(vein));
    }

    /// <summary>Death, a warp and a swing each end it with nothing taken.</summary>
    [Theory]
    [InlineData("death")]
    [InlineData("warp")]
    [InlineData("swing")]
    public void Death_a_warp_and_a_swing_end_it(string what)
    {
        var (zone, player, vein) = AtVein();
        Use(zone, player, vein, 1);

        if (what == "death")
        {
            var pools = zone.World.Read<VitalPools>(player);
            using var write = zone.World.Write<VitalPools>(player);
            write.Value = pools with { Hp = 0 };
        }
        else if (what == "warp")
        {
            var position = zone.World.Read<Position>(player);
            using var write = zone.World.Write<Position>(player);
            write.Value = position with { Map = new MapId(Guid.NewGuid()) };
        }
        else
        {
            var attack = zone.World.Read<AttackState>(player);
            using var write = zone.World.Write<AttackState>(player);
            write.Value = attack with { LastSwingTick = 2 };
        }

        Run(zone, 2, 6);

        Assert.False(zone.World.Read<GatheringJob>(player).IsWorking);
        Assert.False(zone.World.Has<GatheringNode>(vein));
        Assert.Equal(0, Rocks(zone, player));
    }

    private static (InventoryZone Zone, EntityHandle Player, EntityHandle Vein) AtVein(InventoryState? inventory = null)
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var player = zone.AddPlayer(1, Tile, inventory: inventory);
        var vein = zone.AddNpc(2, Ahead, InventoryTestKit.Vein);
        return (zone, player, vein);
    }

    private static void Talk(InventoryZone zone, EntityHandle player, EntityHandle vein) =>
        zone.AddCommand(new PlayerCommand<Interact>(player, 1, new Interact(vein)));

    private static void Use(InventoryZone zone, EntityHandle player, EntityHandle vein, long tick)
    {
        Talk(zone, player, vein);
        zone.RunPhase(SystemPhase.Simulation, tick);
    }

    private static void Run(InventoryZone zone, long from, long to)
    {
        for (var tick = from; tick <= to; tick++)
        {
            zone.RunPhase(SystemPhase.Simulation, tick);
        }
    }

    private static int Rocks(InventoryZone zone, EntityHandle player) =>
        zone.World.Read<InventoryState>(player).Slots.ToArray()
            .Sum(static stack => stack.Item == InventoryTestKit.Rock ? stack.Amount : 0);

    private static CommandRejectionReason Refusal(InventoryZone zone) =>
        Assert.Single(zone.Events<CommandRejectedEvent>().ToArray()).Reason;
}
