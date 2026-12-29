using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Localization;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Tests.Inventory;
using CryBits.Gameplay.Shared.Crafting;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Crafting;

/// <summary>Recipes that must be learned, and materials named by category.</summary>
public sealed class LearnedAndCategoryRecipeTests
{
    private static readonly TilePosition Tile = new(5, 5);
    private static readonly ContentId<ItemCategoryDefinition> Wood = new(
        Guid.Parse("54000000-0000-4000-8000-000000000001")
    );
    private static readonly ContentId<ItemCategoryDefinition> Oak = new(
        Guid.Parse("54000000-0000-4000-8000-000000000002")
    );
    private static readonly ContentId<RecipeDefinition> Recipe = new(
        Guid.Parse("51000000-0000-4000-8000-0000000000aa")
    );

    // The rock of the fixture is oak, which is a wood, and the gem is some other wood.
    private static readonly ContentId<ItemDefinition> OakLog = InventoryTestKit.Rock;
    private static readonly ContentId<ItemDefinition> PineLog = InventoryTestKit.Gem;

    /// <summary>A category takes anything in it and in its child categories.</summary>
    [Fact]
    public void Any_of_a_category_counts_its_child_categories()
    {
        var (zone, player) = Hand(Any(Wood, 2), InventoryTestKit.Inventory((OakLog, 1), (PineLog, 1)));

        Make(zone, player, 1);

        Assert.Empty(zone.Events<CommandRejectedEvent>().ToArray().Select(static e => e.Reason));
        Assert.Equal(1, zone.World.Read<InventoryState>(player).UsedSlotCount);
        Assert.Single(zone.Events<ItemCraftedEvent>().ToArray());
    }

    /// <summary>One short of a category takes nothing.</summary>
    [Fact]
    public void Too_little_of_a_category_changes_nothing()
    {
        var bag = InventoryTestKit.Inventory((PineLog, 1), (InventoryTestKit.Sword, 1));
        var (zone, player) = Hand(Any(Wood, 2), bag);

        Make(zone, player, 1);

        Assert.Equal(bag, zone.World.Read<InventoryState>(player));
    }

    /// <summary>
    /// The deeper category and the named item are served first, and the wider one leaves them what it can.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_more_specific_material_is_served_first(bool named)
    {
        var specific = named ? new RecipeMaterial { Item = OakLog } : Any(Oak, 1);
        var (zone, player) = Hand([Any(Wood, 1), specific], InventoryTestKit.Inventory((OakLog, 2), (PineLog, 2)));

        Make(zone, player, 1);
        Make(zone, player, 2);

        // Two plates and no log.
        Assert.All(
            zone.World.Read<InventoryState>(player).Slots.ToArray().Where(static stack => !stack.IsEmpty),
            static stack => Assert.Equal(InventoryTestKit.Plate, stack.Item)
        );
        Assert.Equal(2, zone.World.Read<InventoryState>(player).UsedSlotCount);
    }

    /// <summary>A slot offered in a trade is not used for a category either.</summary>
    [Fact]
    public void A_category_leaves_an_offered_slot_alone()
    {
        var bag = InventoryTestKit.Inventory((OakLog, 2), (PineLog, 1));
        var (zone, player) = Hand(Any(Wood, 2), bag, new StubReservations(0));

        Make(zone, player, 1);

        Assert.Equal(bag, zone.World.Read<InventoryState>(player));
    }

    /// <summary>A recipe that must be learned is refused until it is.</summary>
    [Fact]
    public void A_recipe_not_learned_is_refused()
    {
        var (zone, player) = Hand(Any(Wood, 1), InventoryTestKit.Inventory((OakLog, 2)), learned: true);

        Make(zone, player, 1);
        Assert.Empty(zone.Events<ItemCraftedEvent>().ToArray());

        using (var write = zone.World.Write<RecipeBook>(player))
        {
            write.Value = write.Value.WithEntry(0, Recipe);
        }

        Make(zone, player, 2);
        Assert.Single(zone.Events<ItemCraftedEvent>().ToArray());
    }

    /// <summary>A scroll teaches once; used again it is not spent.</summary>
    [Fact]
    public void A_scroll_that_teaches_nothing_is_not_spent()
    {
        var (zone, player) = Hand(
            Any(Wood, 1),
            InventoryTestKit.Inventory((InventoryTestKit.Elixir, 1)),
            learned: true,
            scroll: true
        );

        zone.AddCommand(new PlayerCommand<UseItem>(player, 1, new UseItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.True(zone.World.Read<RecipeBook>(player).Knows(Recipe));
        Assert.Equal(0, zone.World.Read<InventoryState>(player).UsedSlotCount);
        Assert.Equal(Recipe, Assert.Single(zone.Events<RecipeLearnedEvent>().ToArray()).Recipe);

        using (var write = zone.World.Write<InventoryState>(player))
        {
            write.Value = InventoryTestKit.Inventory((InventoryTestKit.Elixir, 1));
        }

        zone.AddCommand(new PlayerCommand<UseItem>(player, 2, new UseItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 2);

        Assert.Equal(
            CommandRejectionReason.AlreadyKnown,
            Assert.Single(zone.Events<CommandRejectedEvent>().ToArray()).Reason
        );
        var kept = zone.World.Read<InventoryState>(player).GetSlot(0);
        Assert.Equal((InventoryTestKit.Elixir, 1), (kept.Item, kept.Amount));
        Assert.Empty(zone.Events<RecipeLearnedEvent>().ToArray().Skip(1));
        Assert.Equal(1, zone.World.Read<RecipeBook>(player).Count);
    }

    private static RecipeMaterial Any(ContentId<ItemCategoryDefinition> category, int amount) =>
        new() { Category = category, Amount = amount };

    private static void Make(InventoryZone zone, EntityHandle player, long tick)
    {
        zone.AddCommand(new PlayerCommand<CraftRecipe>(player, (uint)tick, new CraftRecipe(Recipe, 1)));
        zone.RunPhase(SystemPhase.Simulation, tick);
    }

    private static (InventoryZone Zone, EntityHandle Player) Hand(
        RecipeMaterial material,
        InventoryState bag,
        StubReservations? reservations = null,
        bool learned = false,
        bool scroll = false
    ) => Hand([material], bag, reservations, learned, scroll);

    private static (InventoryZone Zone, EntityHandle Player) Hand(
        RecipeMaterial[] materials,
        InventoryState bag,
        StubReservations? reservations = null,
        bool learned = false,
        bool scroll = false
    )
    {
        var content = InventoryTestKit.NewContent(withSecondCurrency: true);
        var items = content.Definitions.Items.Items.Select(item =>
            item.Id == OakLog ? item with { Category = Oak }
            : item.Id == PineLog ? item with { Category = Wood }
            : item.Id == InventoryTestKit.Elixir && scroll
                ? item with
                {
                    Effects = [new LearnRecipeEffect(Recipe)],
                    PotionExperience = 0,
                }
            : item
        );
        content = content.WithDefinitions(
            content.Definitions with
            {
                Items = new DefinitionCatalog<ItemDefinition>([.. items]),
                ItemCategories = new DefinitionCatalog<ItemCategoryDefinition>([
                    new ItemCategoryDefinition
                    {
                        Id = Wood,
                        Name = new LocalizationKey("category.wood"),
                        Key = "wood",
                    },
                    new ItemCategoryDefinition
                    {
                        Id = Oak,
                        Name = new LocalizationKey("category.oak"),
                        Key = "oak",
                        Parent = Wood,
                    },
                ]),
                Recipes = new DefinitionCatalog<RecipeDefinition>([
                    new RecipeDefinition
                    {
                        Id = Recipe,
                        Name = new LocalizationKey("recipe.plate.name"),
                        MustBeLearned = learned,
                        Ingredients = [.. materials],
                        Results = [new RecipeItem { Item = InventoryTestKit.Plate }],
                    },
                ]),
            }
        );
        var zone = InventoryTestKit.NewZone(content, reservations);
        return (zone, zone.AddPlayer(1, Tile, inventory: bag));
    }
}
