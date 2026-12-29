using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Rules;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.History;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Crafting;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Tests.Inventory;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Crafting;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Professions;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Crafting;

/// <summary>Crafting: materials become results in one step, or nothing happens.</summary>
public sealed class CraftingTests
{
    private static readonly TilePosition Tile = new(5, 5);

    /// <summary>The materials and the money go, and the result arrives.</summary>
    [Fact]
    public void Materials_become_the_result()
    {
        var (zone, player) = AtForge(
            InventoryTestKit.Inventory((InventoryTestKit.Rock, 4), (InventoryTestKit.Gold, 10))
        );

        Craft(zone, player, 2);

        var bag = zone.World.Read<InventoryState>(player);
        Assert.Equal(new ItemStack(InventoryTestKit.Rock, 1), bag.GetSlot(0));
        Assert.Equal(new ItemStack(InventoryTestKit.Gold, 8), bag.GetSlot(1));
        Assert.Equal(new ItemStack(InventoryTestKit.Plate, 1), bag.GetSlot(2));
        Assert.Equal(InventoryTestKit.ForgePlate, Assert.Single(zone.Events<ItemCraftedEvent>().ToArray()).Recipe);
    }

    /// <summary>One material short takes nothing, not even what was there.</summary>
    [Fact]
    public void A_missing_material_changes_nothing()
    {
        var inventory = InventoryTestKit.Inventory((InventoryTestKit.Rock, 3), (InventoryTestKit.Gold, 1));
        var (zone, player) = AtForge(inventory);

        Craft(zone, player, 2);

        Assert.Equal(inventory, zone.World.Read<InventoryState>(player));
        Assert.Equal(CommandRejectionReason.MissingIngredients, Refusal(zone));
    }

    /// <summary>A result that does not fit keeps the materials.</summary>
    [Fact]
    public void A_full_bag_keeps_the_materials()
    {
        var inventory = InventoryTestKit
            .Full(InventoryTestKit.Sword)
            .WithSlot(0, new ItemStack(InventoryTestKit.Rock, 4))
            .WithSlot(1, new ItemStack(InventoryTestKit.Gold, 10));
        var (zone, player) = AtForge(inventory);

        Craft(zone, player, 2);

        Assert.Equal(inventory, zone.World.Read<InventoryState>(player));
        Assert.Equal(CommandRejectionReason.InventoryFull, Refusal(zone));
    }

    /// <summary>Asking twice in one tick with materials for once makes one.</summary>
    [Fact]
    public void Asking_twice_at_once_makes_only_what_the_materials_allow()
    {
        var (zone, player) = AtForge(
            InventoryTestKit.Inventory((InventoryTestKit.Rock, 3), (InventoryTestKit.Gold, 2))
        );

        Send(zone, player, 1);
        Send(zone, player, 2);
        zone.RunPhase(SystemPhase.Simulation, 2);

        var bag = zone.World.Read<InventoryState>(player);
        Assert.Equal(1, bag.UsedSlotCount);
        Assert.Equal(new ItemStack(InventoryTestKit.Plate, 1), bag.GetSlot(0));
        Assert.Single(zone.Events<ItemCraftedEvent>().ToArray());
    }

    /// <summary>A material offered in a trade is not used up.</summary>
    [Fact]
    public void A_slot_offered_in_a_trade_is_left_alone()
    {
        var inventory = InventoryTestKit.Inventory((InventoryTestKit.Rock, 4), (InventoryTestKit.Gold, 10));
        var (zone, player) = AtForge(inventory, new StubReservations(0));

        Craft(zone, player, 2);

        Assert.Equal(inventory, zone.World.Read<InventoryState>(player));
    }

    /// <summary>Walking away closes the place, and nothing can be made after.</summary>
    [Fact]
    public void Walking_away_closes_the_place()
    {
        var inventory = InventoryTestKit.Inventory((InventoryTestKit.Rock, 3), (InventoryTestKit.Gold, 2));
        var (zone, player) = AtForge(inventory);
        var position = zone.World.Read<Position>(player);
        using (var write = zone.World.Write<Position>(player))
        {
            write.Value = position with { World = new TilePosition(9, 5).ToWorldCenter() };
        }

        Craft(zone, player, 2);

        Assert.False(zone.World.Read<CraftingSession>(player).IsOpen);
        Assert.Equal(inventory, zone.World.Read<InventoryState>(player));
        Assert.Equal(CommandRejectionReason.InvalidState, Refusal(zone));
    }

    /// <summary>A number of them is made one after another, each paid for when it is done.</summary>
    [Fact]
    public void A_run_makes_one_after_another_and_stops_at_the_number()
    {
        var (zone, player) = AtForge(InventoryTestKit.Inventory((InventoryTestKit.Rock, 5)));

        Send(zone, player, 2, InventoryTestKit.SlowPlate, count: 3);
        Run(zone, 2, 4);
        Assert.Equal((5, 0), Held(zone, player));
        Run(zone, 5, 5);
        Assert.Equal((4, 1), Held(zone, player));
        Run(zone, 6, 20);

        Assert.Equal((2, 3), Held(zone, player));
        Assert.False(zone.World.Read<CraftingJob>(player).IsWorking);
    }

    /// <summary>A run ends when the materials do.</summary>
    [Fact]
    public void A_run_ends_when_the_materials_do()
    {
        var (zone, player) = AtForge(InventoryTestKit.Inventory((InventoryTestKit.Rock, 2)));

        Send(zone, player, 2, InventoryTestKit.SlowPlate, count: 10);
        Run(zone, 2, 20);

        Assert.Equal((0, 2), Held(zone, player));
        Assert.False(zone.World.Read<CraftingJob>(player).IsWorking);
    }

    /// <summary>Moving, being hit, stopping and closing all end a run and keep what is left.</summary>
    [Theory]
    [InlineData("move")]
    [InlineData("hit")]
    [InlineData("stop")]
    [InlineData("close")]
    public void A_run_is_ended_by(string how)
    {
        var (zone, player) = AtForge(InventoryTestKit.Inventory((InventoryTestKit.Rock, 5)));
        Send(zone, player, 2, InventoryTestKit.SlowPlate, count: 5);
        Run(zone, 2, 5);

        switch (how)
        {
            case "move":
                var position = zone.World.Read<Position>(player);
                using (var write = zone.World.Write<Position>(player))
                {
                    write.Value = position with { World = position.World with { X = position.World.X + 1 } };
                }

                break;
            case "hit":
                using (var write = zone.World.Write<AttackState>(player))
                {
                    write.Value = write.Value with { LastHitTick = 6 };
                }

                break;
            case "stop":
                zone.AddCommand(new PlayerCommand<StopCrafting>(player, 3, default));
                break;
            default:
                zone.AddCommand(new PlayerCommand<CloseCrafting>(player, 3, default));
                break;
        }

        Run(zone, 6, 20);

        Assert.Equal((4, 1), Held(zone, player));
        Assert.False(zone.World.Read<CraftingJob>(player).IsWorking);
        Assert.Equal(how != "close", zone.World.Read<CraftingSession>(player).IsOpen);
    }

    /// <summary>A tool must be carried or worn, and stays.</summary>
    [Fact]
    public void A_tool_is_needed_and_stays()
    {
        var (zone, player) = AtForge(InventoryTestKit.Inventory((InventoryTestKit.Rock, 2)));

        Send(zone, player, 2, InventoryTestKit.ToolPlate);
        zone.RunPhase(SystemPhase.Simulation, 2);
        Assert.Equal(CommandRejectionReason.MissingTool, Refusal(zone));
        Assert.Equal((2, 0), Held(zone, player));

        using (var write = zone.World.Write<InventoryState>(player))
        {
            write.Value = write.Value.WithSlot(1, new ItemStack(InventoryTestKit.Sword, 1));
        }

        Send(zone, player, 3, InventoryTestKit.ToolPlate);
        zone.RunPhase(SystemPhase.Simulation, 3);

        Assert.Equal((1, 1), Held(zone, player));
        Assert.Equal(new ItemStack(InventoryTestKit.Sword, 1), zone.World.Read<InventoryState>(player).GetSlot(1));
    }

    /// <summary>A failed attempt loses the materials unless the recipe keeps them.</summary>
    [Fact]
    public void A_failed_attempt_loses_or_keeps_the_materials_as_the_recipe_says()
    {
        var (zone, player) = AtForge(InventoryTestKit.Inventory((InventoryTestKit.Rock, 2)));

        Send(zone, player, 20, InventoryTestKit.LuckyPlate);
        zone.RunPhase(SystemPhase.Simulation, 2);
        Assert.Equal((1, 0), Held(zone, player));

        Send(zone, player, 3, InventoryTestKit.SafePlate);
        zone.RunPhase(SystemPhase.Simulation, 3);
        Assert.Equal((1, 0), Held(zone, player));
    }

    /// <summary>A condition is asked of the player.</summary>
    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    public void A_condition_decides_who_may_make(int level, int made)
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var player = zone.AddPlayer(
            1,
            Tile,
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Rock, 1)),
            level: level
        );

        Send(zone, player, 1, InventoryTestKit.ExpertPlate);
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(made, Held(zone, player).Plates);
    }

    /// <summary>A recipe without a crafting place is made anywhere; one with a place only there.</summary>
    [Fact]
    public void Only_a_recipe_without_a_place_is_made_away_from_one()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var player = zone.AddPlayer(1, Tile, inventory: InventoryTestKit.Inventory((InventoryTestKit.Rock, 2)));

        Send(zone, player, 1, InventoryTestKit.SlowPlate);
        zone.RunPhase(SystemPhase.Simulation, 1);
        Assert.Equal(CommandRejectionReason.InvalidState, Refusal(zone));
        Assert.Equal((2, 0), Held(zone, player));

        Send(zone, player, 2, InventoryTestKit.HandPlate);
        zone.RunPhase(SystemPhase.Simulation, 2);
        Assert.Equal((1, 1), Held(zone, player));
    }

    /// <summary>Another place's recipe and one that does not exist change nothing.</summary>
    [Fact]
    public void The_wrong_place_and_an_unknown_recipe_are_refused()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var player = zone.AddPlayer(1, Tile, inventory: InventoryTestKit.Inventory((InventoryTestKit.Rock, 2)));
        Assert.True(CraftingSystem.Open(zone.World, zone.Content, player, InventoryTestKit.Loom));

        Send(zone, player, 1, InventoryTestKit.SlowPlate);
        Send(zone, player, 2, new(Guid.NewGuid()));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal((2, 0), Held(zone, player));
        Assert.Equal(2, zone.Events<CommandRejectedEvent>().Length);
    }

    /// <summary>Each player has their own window, run and bag.</summary>
    [Fact]
    public void Two_players_craft_on_their_own()
    {
        var (zone, first) = AtForge(InventoryTestKit.Inventory((InventoryTestKit.Rock, 2)));
        var second = zone.AddPlayer(2, Tile, inventory: InventoryTestKit.Inventory((InventoryTestKit.Rock, 2)));
        Assert.True(CraftingSystem.Open(zone.World, zone.Content, second, InventoryTestKit.Forge));

        Send(zone, first, 2, InventoryTestKit.SlowPlate, count: 2);
        Send(zone, second, 2, InventoryTestKit.SlowPlate, count: 2);
        Run(zone, 2, 5);
        zone.AddCommand(new PlayerCommand<StopCrafting>(second, 3, default));
        Run(zone, 6, 20);

        Assert.Equal((0, 2), Held(zone, first));
        Assert.Equal((1, 1), Held(zone, second));
    }

    /// <summary>Talking to an NPC with a crafting place opens it.</summary>
    [Fact]
    public void Talking_to_the_keeper_of_a_place_opens_it()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var player = zone.AddPlayer(1, Tile);
        var smith = zone.AddNpc(2, new TilePosition(6, 5), InventoryTestKit.Smith);

        zone.AddCommand(new PlayerCommand<Interact>(player, 1, new Interact(smith)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(InventoryTestKit.Forge, zone.World.Read<CraftingSession>(player).Station);
        Assert.Equal(InventoryTestKit.Forge, Assert.Single(zone.Events<CraftingOpenedEvent>().ToArray()).Station);
    }

    /// <summary>History says the materials went and the result came from crafting.</summary>
    [Fact]
    public void History_records_crafting_as_its_own_reason()
    {
        var journal = new Journal();
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent(), history: journal);
        var player = zone.AddPlayer(1, Tile, inventory: InventoryTestKit.Inventory((InventoryTestKit.Rock, 1)));

        Send(zone, player, 1, InventoryTestKit.HandPlate);
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(
            [
                (InventoryTestKit.Rock, ItemHistoryReasons.Crafting),
                (InventoryTestKit.Plate, ItemHistoryReasons.Crafting),
            ],
            journal
                .Facts.Select(static fact => (fact.Item, fact.Reason))
                .OrderBy(static fact => fact.Item == InventoryTestKit.Plate)
        );
    }

    /// <summary>A hit that lands after crafting ran, in the tick a run started, still ends it.</summary>
    [Fact]
    public void A_hit_in_the_starting_tick_ends_a_run()
    {
        var (zone, player) = AtForge(InventoryTestKit.Inventory((InventoryTestKit.Rock, 2)));
        Send(zone, player, 2, InventoryTestKit.SlowPlate, count: 2);
        Run(zone, 2, 2);
        var attack = zone.World.Read<AttackState>(player);
        using (var write = zone.World.Write<AttackState>(player))
        {
            write.Value = attack with { LastHitTick = 2 };
        }

        Run(zone, 3, 3);

        Assert.False(zone.World.Read<CraftingJob>(player).IsWorking);
        Assert.Equal(CommandRejectionReason.Attacked, Refusal(zone));
        Assert.Equal((2, 0), Held(zone, player));
    }

    /// <summary>The server says which recipes with requirements the player may make.</summary>
    [Fact]
    public void Asking_tells_whether_requirements_are_met()
    {
        var (zone, player) = AtForge(InventoryTestKit.Inventory());

        zone.AddCommand(new PlayerCommand<CheckRecipes>(player, 2, default));
        zone.RunPhase(SystemPhase.Simulation, 2);

        var told = Assert.Single(zone.Events<RecipeCheckedEvent>().ToArray());
        Assert.Equal((InventoryTestKit.ExpertPlate, false), (told.Recipe, told.Allowed));
    }

    /// <summary>Making something teaches, a new level is told, and what needs it then opens.</summary>
    [Fact]
    public void Practice_raises_the_level_that_recipes_ask_for()
    {
        var (zone, player) = AtForge(InventoryTestKit.Inventory((InventoryTestKit.Rock, 3)));

        Send(zone, player, 2, InventoryTestKit.MasterPlate);
        zone.RunPhase(SystemPhase.Simulation, 2);
        Assert.Equal(CommandRejectionReason.ProfessionTooLow, Refusal(zone));
        Assert.Equal((3, 0), Held(zone, player));

        Send(zone, player, 3, InventoryTestKit.PracticePlate);
        zone.RunPhase(SystemPhase.Simulation, 3);
        Assert.Equal(2, Assert.Single(zone.Events<ProfessionLevelEvent>().ToArray()).Level);

        Send(zone, player, 4, InventoryTestKit.MasterPlate);
        zone.RunPhase(SystemPhase.Simulation, 4);
        Assert.Equal((1, 2), Held(zone, player));
        Assert.Equal(10, zone.World.Read<ProfessionBook>(player).Experience(InventoryTestKit.Craft));
    }

    /// <summary>What is far below the character teaches nothing.</summary>
    [Theory]
    [InlineData(1, 1, 20)]
    [InlineData(3, 1, 12)]
    [InlineData(6, 1, 0)]
    public void Easier_things_teach_less(int level, int needed, int gained) =>
        Assert.Equal(gained, ProfessionRules.Gain(20, level, needed));

    private sealed class Journal : IItemHistoryJournal
    {
        public List<ItemHistoryFact> Facts { get; } = [];

        public bool TryRecord(in ItemHistoryFact fact)
        {
            Facts.Add(fact);
            return true;
        }
    }

    private static void Run(InventoryZone zone, long from, long to)
    {
        for (var tick = from; tick <= to; tick++)
        {
            zone.RunPhase(SystemPhase.Simulation, tick);
        }
    }

    private static (int Rocks, int Plates) Held(InventoryZone zone, EntityHandle player)
    {
        var (rocks, plates) = (0, 0);
        foreach (var stack in zone.World.Read<InventoryState>(player).Slots)
        {
            rocks += stack.Item == InventoryTestKit.Rock ? stack.Amount : 0;
            plates += stack.Item == InventoryTestKit.Plate ? stack.Amount : 0;
        }

        return (rocks, plates);
    }

    private static (InventoryZone Zone, EntityHandle Player) AtForge(
        InventoryState inventory,
        StubReservations? reservations = null
    )
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent(), reservations);
        var player = zone.AddPlayer(1, Tile, inventory: inventory);
        Assert.True(CraftingSystem.Open(zone.World, zone.Content, player, InventoryTestKit.Forge));
        zone.RunPhase(SystemPhase.Simulation, 1);
        return (zone, player);
    }

    private static void Send(InventoryZone zone, EntityHandle player, uint sequence) =>
        Send(zone, player, sequence, InventoryTestKit.ForgePlate);

    private static void Send(
        InventoryZone zone,
        EntityHandle player,
        uint sequence,
        ContentId<RecipeDefinition> recipe,
        int count = 1
    ) => zone.AddCommand(new PlayerCommand<CraftRecipe>(player, sequence, new CraftRecipe(recipe, count)));

    private static void Craft(InventoryZone zone, EntityHandle player, long tick)
    {
        Send(zone, player, (uint)tick);
        zone.RunPhase(SystemPhase.Simulation, tick);
    }

    private static CommandRejectionReason Refusal(InventoryZone zone) =>
        Assert.Single(zone.Events<CommandRejectedEvent>().ToArray()).Reason;
}
