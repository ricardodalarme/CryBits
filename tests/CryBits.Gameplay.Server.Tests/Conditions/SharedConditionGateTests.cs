using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Shops;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Conditions;

/// <summary>
/// Proves that one shared condition works across warps/doors, map areas, shops (entry and buy),
/// and quests (start and completion) without custom code.
/// </summary>
public sealed class SharedConditionGateTests
{
    private static readonly ContentId<ItemDefinition> KeyItemId = new(
        Guid.Parse("aaaa0000-0000-4000-8000-000000000001")
    );
    private static readonly ContentId<ItemDefinition> GoldItemId = new(
        Guid.Parse("aaaa0000-0000-4000-8000-000000000002")
    );
    private static readonly ContentId<ItemDefinition> GoodsItemId = new(
        Guid.Parse("aaaa0000-0000-4000-8000-000000000003")
    );
    private static readonly ContentId<ShopDefinition> ShopId = new(Guid.Parse("bbbb0000-0000-4000-8000-000000000001"));
    private static readonly ContentId<QuestDefinition> QuestId = new(
        Guid.Parse("cccc0000-0000-4000-8000-000000000001")
    );
    private static readonly MapId DestMapId = new(Guid.Parse("dddd0000-0000-4000-8000-000000000002"));

    private static readonly Condition KeyAndNightGate = new AllCondition([
        new HasItemCondition(KeyItemId, 1),
        new VariableCondition("is_night", VariableScope.World, ComparisonOperator.GreaterOrEqual, 1),
    ]);

    /// <summary>A warp/door gated by a shared condition blocks passage until both the item and variable hold.</summary>
    [Fact]
    public void Warp_and_map_area_enforce_shared_conditions()
    {
        var baseContent = CoreSystemTestKit.NewContent(
            CoreSystemTestKit.Rules(movement: new Content.Rules.MovementRules(1024, 1024, 3, 2))
        );
        var sourceMap = baseContent.Maps.Items[0];
        var destDef = sourceMap.Definition with
        {
            Id = DestMapId,
            Name = new LocalizationKey("map.dest.name"),
            Warps = [],
            Areas = [],
        };
        var destMap = new MapContent(destDef, sourceMap.Chunks);
        var gatedSourceDef = sourceMap.Definition with
        {
            Warps =
            [
                new WarpEdge(
                    new TilePosition(3, 2),
                    new WarpTarget(DestMapId, new TilePosition(5, 5), Direction.Down),
                    [KeyAndNightGate]
                ),
            ],
        };
        var gatedSource = new MapContent(gatedSourceDef, sourceMap.Chunks);
        var content = WithExtraDefinitions(baseContent, [gatedSource, destMap]);

        var variables = new VariableStore();
        var parties = new PartyRegistry(PartyRules.Default);
        var zone = new CoreZone(content, withSystems: false, additional: [new MovementSystem(variables, parties)]);

        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(2, 2));
        zone.World.Add(player, InventoryState.Empty);

        // Step right onto (3,2) without key or night -> does NOT warp.
        zone.AddCommand(new MoveCommand(player, 1, Heading.FromVector(1, 0).Value, MovementMode.Walk));
        zone.RunPhase(SystemPhase.Simulation, 1);
        Assert.Equal(sourceMap.Definition.Id, zone.World.Read<Position>(player).Map);
        Assert.Equal(new TilePosition(3, 2), zone.World.Read<Position>(player).Tile);

        // Step back to (2,2), grant key + set world.is_night = 1, step onto (3,2) -> warps!
        zone.AddCommand(new MoveCommand(player, 2, Heading.FromVector(-1, 0).Value, MovementMode.Walk));
        zone.RunPhase(SystemPhase.Simulation, 2);
        using (var inv = zone.World.Write<InventoryState>(player))
        {
            inv.Value = InventoryState.Empty.WithSlot(0, new ItemStack(KeyItemId, 1));
        }

        variables.SetSwitch(VariableScope.World, Guid.Empty, "is_night", true);

        zone.AddCommand(new MoveCommand(player, 3, Heading.FromVector(1, 0).Value, MovementMode.Walk));
        zone.RunPhase(SystemPhase.Simulation, 3);
        Assert.Equal(DestMapId, zone.World.Read<Position>(player).Map);
        Assert.Equal(new TilePosition(5, 5), zone.World.Read<Position>(player).Tile);
    }

    /// <summary>A warp condition that reads the game day receives the system's day provider.</summary>
    [Fact]
    public void Warp_conditions_see_the_movement_systems_game_day()
    {
        var baseContent = CoreSystemTestKit.NewContent(
            CoreSystemTestKit.Rules(movement: new Content.Rules.MovementRules(1024, 1024, 3, 2))
        );
        var sourceMap = baseContent.Maps.Items[0];
        var destDef = sourceMap.Definition with
        {
            Id = DestMapId,
            Name = new LocalizationKey("map.day_dest.name"),
            Warps = [],
            Areas = [],
        };
        var destMap = new MapContent(destDef, sourceMap.Chunks);
        var gatedSource = new MapContent(
            sourceMap.Definition with
            {
                Warps =
                [
                    new WarpEdge(
                        new TilePosition(3, 2),
                        new WarpTarget(DestMapId, new TilePosition(5, 5), Direction.Down),
                        [new FormulaCondition("day == 2")]
                    ),
                ],
            },
            sourceMap.Chunks
        );
        var content = WithExtraDefinitions(baseContent, [gatedSource, destMap]);
        var zone = new CoreZone(
            content,
            withSystems: false,
            additional: [new MovementSystem(day: new TestDay { Today = 2 })]
        );
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(2, 2));

        zone.AddCommand(new MoveCommand(player, 1, Heading.FromVector(1, 0).Value, MovementMode.Walk));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(DestMapId, zone.World.Read<Position>(player).Map);
        Assert.Equal(new TilePosition(5, 5), zone.World.Read<Position>(player).Tile);
    }

    /// <summary>Shop entry and buy conditions gate opening and purchasing using the same shared condition.</summary>
    [Fact]
    public void Shop_entry_and_buy_enforce_shared_conditions()
    {
        var baseContent = CoreSystemTestKit.NewContent(CoreSystemTestKit.Rules());
        var content = WithExtraDefinitions(baseContent, [.. baseContent.Maps.Items]);
        var variables = new VariableStore();
        var parties = new PartyRegistry(PartyRules.Default);
        var zone = new CoreZone(
            content,
            withSystems: true,
            additional:
            [
                new Server.Inventory.InventorySystem(),
                new Server.Equipment.EquipmentSystem(),
                new ShopSystem(variables: variables, parties: parties),
            ]
        );

        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(2, 2));
        var keeper = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(3, 2));
        zone.World.Add(player, new ShopSession(ContentId<ShopDefinition>.Empty, false));
        zone.World.Add(player, InventoryState.Empty.WithSlot(0, new ItemStack(GoldItemId, 50)));

        // Without key + night -> shop refuses entry.
        Assert.False(
            ShopSystem.TryOpen(zone.World, content, player, keeper, out _, variables: variables, parties: parties)
        );

        // Grant key + set night -> shop opens!
        using (var inv = zone.World.Write<InventoryState>(player))
        {
            inv.Value = inv.Value.WithSlot(1, new ItemStack(KeyItemId, 1));
        }

        variables.SetSwitch(VariableScope.World, Guid.Empty, "is_night", true);
        Assert.True(
            ShopSystem.TryOpen(zone.World, content, player, keeper, out _, variables: variables, parties: parties)
        );

        // Buy requires var.vip >= 1 -> rejected before setting var.vip.
        zone.AddCommand(new PlayerCommand<BuyItem>(player, 1, new BuyItem(ShopId, GoodsItemId, 1)));
        zone.RunPhase(SystemPhase.Simulation, 1);
        Assert.Equal(0, QuestRules.Carried(zone.World, player, GoodsItemId));

        // Set var.vip = 1 -> purchase succeeds!
        variables.SetSwitch(VariableScope.Character, zone.World.Entities.Key(player).Value, "vip", true);
        zone.AddCommand(new PlayerCommand<BuyItem>(player, 2, new BuyItem(ShopId, GoodsItemId, 1)));
        zone.RunPhase(SystemPhase.Simulation, 2);
        Assert.Equal(1, QuestRules.Carried(zone.World, player, GoodsItemId));

        // Clear var.vip -> BuyConditions fails, but selling MUST still succeed.
        variables.SetSwitch(VariableScope.Character, zone.World.Entities.Key(player).Value, "vip", false);
        zone.AddCommand(new PlayerCommand<SellItem>(player, 3, new SellItem(ShopId, GoodsItemId, 1)));
        zone.RunPhase(SystemPhase.Simulation, 3);
        Assert.Equal(0, QuestRules.Carried(zone.World, player, GoodsItemId));
    }

    /// <summary>Quest start and complete conditions gate quest availability and readiness.</summary>
    [Fact]
    public void Quest_start_and_complete_enforce_shared_conditions()
    {
        var baseContent = CoreSystemTestKit.NewContent(CoreSystemTestKit.Rules());
        var content = WithExtraDefinitions(baseContent, [.. baseContent.Maps.Items]);
        var variables = new VariableStore();
        var parties = new PartyRegistry(PartyRules.Default);
        var zone = new CoreZone(content, withSystems: false);

        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(2, 2));
        zone.World.Add(player, InventoryState.Empty);
        zone.World.Add(player, default(QuestLog));

        // Locked until key + night hold.
        Assert.Equal(QuestState.Locked, QuestRules.State(zone.World, content, player, QuestId, variables, parties));

        using (var inv = zone.World.Write<InventoryState>(player))
        {
            inv.Value = InventoryState.Empty.WithSlot(0, new ItemStack(KeyItemId, 1));
        }

        variables.SetSwitch(VariableScope.World, Guid.Empty, "is_night", true);
        Assert.Equal(QuestState.Available, QuestRules.State(zone.World, content, player, QuestId, variables, parties));

        // Accept quest (0 objectives); CompleteConditions requires var.blessed >= 1 -> stays Active until blessed.
        using (var log = zone.World.Write<QuestLog>(player))
        {
            log.Value = log.Value.With(0, new QuestEntry(QuestId, 0, 0, 0, 0, false));
        }

        Assert.Equal(QuestState.Active, QuestRules.State(zone.World, content, player, QuestId, variables, parties));

        variables.SetSwitch(VariableScope.Character, zone.World.Entities.Key(player).Value, "blessed", true);
        Assert.Equal(QuestState.Ready, QuestRules.State(zone.World, content, player, QuestId, variables, parties));
    }

    private static ContentSnapshot WithExtraDefinitions(ContentSnapshot baseContent, MapContent[] maps)
    {
        var icon = new AssetId(Guid.Parse("eeee0000-0000-4000-8000-000000000001"));
        var keyItem = new ItemDefinition
        {
            Id = KeyItemId,
            Name = new LocalizationKey("item.key.name"),
            Icon = icon,
            Kind = ItemKind.Quest,
            Stackable = true,
            MaxStack = 10,
            Price = 1,
        };
        var goldItem = new ItemDefinition
        {
            Id = GoldItemId,
            Name = new LocalizationKey("item.gold.name"),
            Icon = icon,
            Kind = ItemKind.Currency,
            Stackable = true,
            MaxStack = 9999,
            Price = 1,
        };
        var goodsItem = new ItemDefinition
        {
            Id = GoodsItemId,
            Name = new LocalizationKey("item.goods.name"),
            Icon = icon,
            Kind = ItemKind.Consumable,
            Stackable = true,
            MaxStack = 10,
            Price = 10,
        };

        var shop = new ShopDefinition
        {
            Id = ShopId,
            Name = new LocalizationKey("shop.gated.name"),
            Items = [new ShopItem(GoodsItemId, 10, 5)],
            EntryConditions = [KeyAndNightGate],
            BuyConditions =
            [
                new VariableCondition("vip", VariableScope.Character, ComparisonOperator.GreaterOrEqual, 1),
            ],
        };

        var npc = baseContent.Definitions.Npcs.Items[0] with { Shop = ShopId };

        var quest = new QuestDefinition
        {
            Id = QuestId,
            Name = new LocalizationKey("quest.gated.name"),
            StartConditions = [KeyAndNightGate],
            CompleteConditions =
            [
                new VariableCondition("blessed", VariableScope.Character, ComparisonOperator.GreaterOrEqual, 1),
            ],
        };

        var definitions = new DefinitionSet(
            baseContent.Definitions.Classes,
            new DefinitionCatalog<ItemDefinition>([keyItem, goldItem, goodsItem]),
            new DefinitionCatalog<NpcDefinition>([npc]),
            new DefinitionCatalog<ShopDefinition>([shop]),
            baseContent.Definitions.Tilesets
        )
        {
            Quests = new DefinitionCatalog<QuestDefinition>([quest]),
        };

        return new ContentSnapshot(
            baseContent.Revision,
            baseContent.SchemaVersion,
            definitions,
            new MapCatalog(maps),
            baseContent.Assets,
            baseContent.Rules,
            baseContent.Localization
        );
    }

    private sealed class TestDay : IGameDay
    {
        public int Today { get; init; }
    }
}
