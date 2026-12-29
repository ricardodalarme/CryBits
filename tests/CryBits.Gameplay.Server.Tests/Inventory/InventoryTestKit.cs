using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Localization;
using CryBits.Content.Rules;
using CryBits.Contracts.Movement;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Bank;
using CryBits.Gameplay.Server.Chat;
using CryBits.Gameplay.Server.Combat;
using CryBits.Gameplay.Server.Crafting;
using CryBits.Gameplay.Server.Death;
using CryBits.Gameplay.Server.Dialogues;
using CryBits.Gameplay.Server.Effects;
using CryBits.Gameplay.Server.Equipment;
using CryBits.Gameplay.Server.Gathering;
using CryBits.Gameplay.Server.Hotbar;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Progression;
using CryBits.Gameplay.Server.Registration;
using CryBits.Gameplay.Server.Shops;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Bank;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Crafting;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Gathering;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Professions;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;

namespace CryBits.Gameplay.Server.Tests.Inventory;

/// <summary>
/// Shared fixtures for the W4-H inventory, equipment, hotbar, and shop tests.
/// </summary>
internal static class InventoryTestKit
{
    /// <summary>The class every fixture player follows.</summary>
    internal static readonly ContentId<ClassDefinition> HeroClass = CoreSystemTestKit.ClassId;

    /// <summary>A second class used to exercise the authored class restriction.</summary>
    internal static readonly ContentId<ClassDefinition> MageClass = new(
        Guid.Parse("77777777-8888-4999-8aaa-bbbbbbbbbbbb")
    );

    /// <summary>The currency item: the only <see cref="ItemKind.Currency"/> definition in the catalog.</summary>
    internal static readonly ContentId<ItemDefinition> Gold = new(Guid.Parse("10000000-0000-4000-8000-000000000001"));

    /// <summary>A consumable that restores hit and magic points and grants experience.</summary>
    internal static readonly ContentId<ItemDefinition> Elixir = new(Guid.Parse("10000000-0000-4000-8000-000000000002"));

    /// <summary>A weapon with positive attribute modifiers.</summary>
    internal static readonly ContentId<ItemDefinition> Sword = new(Guid.Parse("10000000-0000-4000-8000-000000000003"));

    /// <summary>An accessory with a negative endurance modifier, used to exercise the clamp.</summary>
    internal static readonly ContentId<ItemDefinition> CursedCharm = new(
        Guid.Parse("10000000-0000-4000-8000-000000000004")
    );

    /// <summary>A weapon restricted to <see cref="MageClass"/>.</summary>
    internal static readonly ContentId<ItemDefinition> MageStaff = new(
        Guid.Parse("10000000-0000-4000-8000-000000000005")
    );

    /// <summary>A stackable material with a small authored stack cap.</summary>
    internal static readonly ContentId<ItemDefinition> Rock = new(Guid.Parse("10000000-0000-4000-8000-000000000006"));

    /// <summary>An armor piece used to test the unequip path.</summary>
    internal static readonly ContentId<ItemDefinition> Plate = new(Guid.Parse("10000000-0000-4000-8000-000000000007"));

    /// <summary>A second currency item, used to exercise the ambiguous-currency rejection.</summary>
    internal static readonly ContentId<ItemDefinition> Gem = new(Guid.Parse("10000000-0000-4000-8000-000000000008"));

    /// <summary>The shop the merchant NPC opens.</summary>
    internal static readonly ContentId<ShopDefinition> Market = new(Guid.Parse("20000000-0000-4000-8000-000000000001"));

    /// <summary>A bank with tabs of four squares: one own, one shared, one for sale.</summary>
    internal static readonly ContentId<BankDefinition> Vault = new(Guid.Parse("40000000-0000-4000-8000-000000000001"));

    /// <summary>The crafting place of the fixture.</summary>
    internal static readonly ContentId<CraftingStationDefinition> Forge = new(
        Guid.Parse("50000000-0000-4000-8000-000000000001")
    );

    /// <summary>Makes one plate of three rocks and two gold at the <see cref="Forge"/>.</summary>
    internal static readonly ContentId<RecipeDefinition> ForgePlate = new(
        Guid.Parse("51000000-0000-4000-8000-000000000001")
    );

    /// <summary>A second crafting place.</summary>
    internal static readonly ContentId<CraftingStationDefinition> Loom = new(
        Guid.Parse("50000000-0000-4000-8000-000000000002")
    );

    /// <summary>One plate of one rock at the forge, three ticks each.</summary>
    internal static readonly ContentId<RecipeDefinition> SlowPlate = new(
        Guid.Parse("51000000-0000-4000-8000-000000000002")
    );

    /// <summary>One plate of one rock, made anywhere.</summary>
    internal static readonly ContentId<RecipeDefinition> HandPlate = new(
        Guid.Parse("51000000-0000-4000-8000-000000000003")
    );

    /// <summary>One plate of one rock, made anywhere with a sword at hand.</summary>
    internal static readonly ContentId<RecipeDefinition> ToolPlate = new(
        Guid.Parse("51000000-0000-4000-8000-000000000004")
    );

    /// <summary>A one in a hundred chance that loses the rock.</summary>
    internal static readonly ContentId<RecipeDefinition> LuckyPlate = new(
        Guid.Parse("51000000-0000-4000-8000-000000000005")
    );

    /// <summary>A one in a hundred chance that keeps the rock.</summary>
    internal static readonly ContentId<RecipeDefinition> SafePlate = new(
        Guid.Parse("51000000-0000-4000-8000-000000000006")
    );

    /// <summary>One plate of one rock from level two.</summary>
    internal static readonly ContentId<RecipeDefinition> ExpertPlate = new(
        Guid.Parse("51000000-0000-4000-8000-000000000007")
    );

    /// <summary>A profession of three levels, ten experience for the second.</summary>
    internal static readonly ContentId<ProfessionDefinition> Craft = new(
        Guid.Parse("53000000-0000-4000-8000-000000000001")
    );

    /// <summary>One plate of one rock that teaches ten.</summary>
    internal static readonly ContentId<RecipeDefinition> PracticePlate = new(
        Guid.Parse("51000000-0000-4000-8000-000000000008")
    );

    /// <summary>One plate of one rock from level two of <see cref="Craft"/>.</summary>
    internal static readonly ContentId<RecipeDefinition> MasterPlate = new(
        Guid.Parse("51000000-0000-4000-8000-000000000009")
    );

    /// <summary>The NPC that names <see cref="Forge"/>.</summary>
    internal static readonly ContentId<NpcDefinition> Smith = new(Guid.Parse("30000000-0000-4000-8000-000000000003"));

    /// <summary>One rock every three ticks, twice, then empty for a second.</summary>
    internal static readonly ContentId<GatheringDefinition> RockVein = new(
        Guid.Parse("52000000-0000-4000-8000-000000000001")
    );

    /// <summary>The same, with a sword at hand.</summary>
    internal static readonly ContentId<GatheringDefinition> HardVein = new(
        Guid.Parse("52000000-0000-4000-8000-000000000002")
    );

    /// <summary>Always one gold.</summary>
    internal static readonly ContentId<LootTableDefinition> VeinFinds = new(
        Guid.Parse("52000000-0000-4000-8000-000000000003")
    );

    /// <summary>The NPC that is a <see cref="RockVein"/>.</summary>
    internal static readonly ContentId<NpcDefinition> Vein = new(Guid.Parse("30000000-0000-4000-8000-000000000004"));

    /// <summary>The NPC that is a <see cref="HardVein"/>.</summary>
    internal static readonly ContentId<NpcDefinition> Seam = new(Guid.Parse("30000000-0000-4000-8000-000000000005"));

    /// <summary>The merchant NPC that names <see cref="Market"/>.</summary>
    internal static readonly ContentId<NpcDefinition> Merchant = new(
        Guid.Parse("30000000-0000-4000-8000-000000000001")
    );

    /// <summary>An NPC with no shop.</summary>
    internal static readonly ContentId<NpcDefinition> PlainNpc = new(
        Guid.Parse("30000000-0000-4000-8000-000000000002")
    );

    /// <summary>The authored stack cap of <see cref="Rock"/>.</summary>
    internal const int RockMaxStack = 5;

    /// <summary>The one visual effect of the fixture.</summary>
    internal static readonly ContentId<VisualEffectDefinition> Sparkle = new(
        Guid.Parse("e27f0000-0000-4000-8000-0000000000aa")
    );

    /// <summary>Creates a content snapshot with the item, shop, class, and NPC fixtures.</summary>
    /// <param name="withCurrency">Whether the catalog publishes the currency item.</param>
    /// <param name="withShopItem">
    /// Whether the shop lists the elixir; a disabled entry exercises the invalid-item rejection.
    /// </param>
    /// <param name="withSecondCurrency">Whether a second <see cref="ItemKind.Currency"/> is published.</param>
    /// <param name="elixirInCatalog">Whether the elixir definition exists while the shop may still list it.</param>
    /// <param name="elixirBuyPrice">The authored elixir buy price, including a negative boundary value.</param>
    /// <param name="elixirSellPrice">The authored elixir sell price, including zero and negative values.</param>
    /// <param name="withShopDefinition">Whether the shop definition is published at all.</param>
    /// <param name="includeWarpMap">Whether the second map is published, for cross-map interactions.</param>
    /// <param name="rules">The game rules, or <see langword="null"/> for the fixture rules.</param>
    /// <param name="shopHours">When the shop opens and closes.</param>
    /// <returns>The pinned content snapshot.</returns>
    internal static ContentSnapshot NewContent(
        bool withCurrency = true,
        bool withShopItem = true,
        bool withSecondCurrency = false,
        bool elixirInCatalog = true,
        int elixirBuyPrice = 10,
        int elixirSellPrice = 4,
        bool withShopDefinition = true,
        bool includeWarpMap = false,
        GameRules? rules = null,
        (int Open, int Close) shopHours = default
    )
    {
        var classes = new DefinitionCatalog<ClassDefinition>([
            new ClassDefinition
            {
                Id = HeroClass,
                Name = new LocalizationKey("class.hero.name"),
                Sprite = CoreSystemTestKit.Asset,
                AllowedGenders = Gender.Unisex,
                BaseStats = new StatBlock(2, 4, 3, 1, 1),
                BaseVitals = new Content.Definitions.Stats.Vitals(100, 50, 100, 50),
                StartMap = CoreSystemTestKit.Map,
                StartPosition = CoreSystemTestKit.ClassStart,
                StartDirection = Direction.Down,
            },
            new ClassDefinition
            {
                Id = MageClass,
                Name = new LocalizationKey("class.mage.name"),
                Sprite = CoreSystemTestKit.Asset,
                AllowedGenders = Gender.Unisex,
                BaseStats = new StatBlock(0, 2, 6, 1, 2),
                BaseVitals = new Content.Definitions.Stats.Vitals(80, 80, 80, 80),
                StartMap = CoreSystemTestKit.Map,
                StartPosition = CoreSystemTestKit.ClassStart,
                StartDirection = Direction.Down,
            },
        ]);

        var items = new List<ItemDefinition>
        {
            new()
            {
                Id = Gold,
                Name = new LocalizationKey("item.gold.name"),
                Icon = CoreSystemTestKit.Asset,
                Kind = ItemKind.Currency,
                Stackable = true,
                MaxStack = 999,
                Price = 1,
            },
            new()
            {
                Id = Elixir,
                Name = new LocalizationKey("item.elixir.name"),
                Icon = CoreSystemTestKit.Asset,
                Kind = ItemKind.Consumable,
                Stackable = true,
                MaxStack = 10,
                Price = 10,
                PotionExperience = 25,
                Effects = [new HealEffect(20), new ChangeVitalEffect(VitalKind.Mp, 10)],
            },
            new()
            {
                Id = Sword,
                Name = new LocalizationKey("item.sword.name"),
                Icon = CoreSystemTestKit.Asset,
                Kind = ItemKind.Equipment,
                Stackable = false,
                MaxStack = 1,
                Price = 100,
                EquipSlot = EquipmentSlot.Weapon,
                Modifiers =
                [
                    new AttributeModifier(AttributeKind.Strength, 2),
                    new AttributeModifier(AttributeKind.Endurance, 3),
                ],
            },
            new()
            {
                Id = CursedCharm,
                Name = new LocalizationKey("item.charm.name"),
                Icon = CoreSystemTestKit.Asset,
                Kind = ItemKind.Equipment,
                Stackable = false,
                MaxStack = 1,
                Price = 50,
                EquipSlot = EquipmentSlot.Accessory,
                Modifiers = [new AttributeModifier(AttributeKind.Endurance, -10)],
            },
            new()
            {
                Id = MageStaff,
                Name = new LocalizationKey("item.staff.name"),
                Icon = CoreSystemTestKit.Asset,
                Kind = ItemKind.Equipment,
                Stackable = false,
                MaxStack = 1,
                Price = 80,
                EquipSlot = EquipmentSlot.Weapon,
                RequiredClass = MageClass,
                Bound = true,
            },
            new()
            {
                Id = Rock,
                Name = new LocalizationKey("item.rock.name"),
                Icon = CoreSystemTestKit.Asset,
                Kind = ItemKind.Material,
                Stackable = true,
                MaxStack = RockMaxStack,
                Price = 5,
            },
            new()
            {
                Id = Plate,
                Name = new LocalizationKey("item.plate.name"),
                Icon = CoreSystemTestKit.Asset,
                Kind = ItemKind.Equipment,
                Stackable = false,
                MaxStack = 1,
                Price = 60,
                EquipSlot = EquipmentSlot.Armor,
                Modifiers = [new AttributeModifier(AttributeKind.Endurance, 5)],
            },
        };

        if (!withCurrency)
        {
            items.RemoveAll(static item => item.Id == Gold);
        }

        if (!elixirInCatalog)
        {
            items.RemoveAll(static item => item.Id == Elixir);
        }

        if (withSecondCurrency)
        {
            items.Add(
                new ItemDefinition
                {
                    Id = Gem,
                    Name = new LocalizationKey("item.gem.name"),
                    Icon = CoreSystemTestKit.Asset,
                    Kind = ItemKind.Currency,
                    Stackable = true,
                    MaxStack = 99,
                    Price = 1,
                }
            );
        }

        var shopItems = new List<ShopItem>
        {
            new(Elixir, BuyPrice: elixirBuyPrice, SellPrice: elixirSellPrice),
            new(Rock, BuyPrice: 5, SellPrice: 1),
            new(Sword, BuyPrice: 100, SellPrice: 40),
        };

        if (!withShopItem)
        {
            shopItems.RemoveAll(static item => item.Item == Elixir);
        }

        var shops = withShopDefinition
            ? new DefinitionCatalog<ShopDefinition>([
                new ShopDefinition
                {
                    Id = Market,
                    Name = new LocalizationKey("shop.market.name"),
                    Items = [.. shopItems],
                    OpenHour = shopHours.Open,
                    CloseHour = shopHours.Close,
                },
            ])
            : DefinitionCatalog<ShopDefinition>.Empty;

        var npcs = new DefinitionCatalog<NpcDefinition>([
            new NpcDefinition
            {
                Id = Merchant,
                Name = new LocalizationKey("npc.merchant.name"),
                Sprite = CoreSystemTestKit.Asset,
                Behavior = NpcBehavior.Idle,
                Stats = new StatBlock(1, 1, 1, 1, 1),
                Vitals = new Content.Definitions.Stats.Vitals(10, 0, 10, 0),
                AggroRangeTiles = 0,
                MovementSpeed = 0,
                ExperienceReward = 0,
                RespawnSeconds = 0,
                Shop = Market,
            },
            new NpcDefinition
            {
                Id = PlainNpc,
                Name = new LocalizationKey("npc.plain.name"),
                Sprite = CoreSystemTestKit.Asset,
                Behavior = NpcBehavior.Idle,
                Stats = new StatBlock(1, 1, 1, 1, 1),
                Vitals = new Content.Definitions.Stats.Vitals(10, 0, 10, 0),
                AggroRangeTiles = 0,
                MovementSpeed = 0,
                ExperienceReward = 0,
                RespawnSeconds = 0,
            },
            new NpcDefinition
            {
                Id = Smith,
                Name = new LocalizationKey("npc.smith.name"),
                Sprite = CoreSystemTestKit.Asset,
                Behavior = NpcBehavior.Idle,
                Stats = new StatBlock(1, 1, 1, 1, 1),
                Vitals = new Content.Definitions.Stats.Vitals(10, 0, 10, 0),
                AggroRangeTiles = 0,
                MovementSpeed = 0,
                ExperienceReward = 0,
                RespawnSeconds = 0,
                Station = Forge,
            },
            Spot(Vein, RockVein),
            Spot(Seam, HardVein),
        ]);

        return new ContentSnapshot(
            CoreSystemTestKit.Revision,
            ContentSchemaVersion.Current,
            new DefinitionSet(
                classes,
                new DefinitionCatalog<ItemDefinition>(items),
                npcs,
                shops,
                DefinitionCatalog<TilesetDefinition>.Empty
            )
            {
                Banks = new DefinitionCatalog<BankDefinition>([
                    new BankDefinition
                    {
                        Id = Vault,
                        Name = new LocalizationKey("bank.vault.name"),
                        TabSlots = 4,
                        SharedTabs = 1,
                        BuyableTabs = 1,
                        TabPrice = 10,
                    },
                ]),
                LootTables = new DefinitionCatalog<LootTableDefinition>([
                    new LootTableDefinition
                    {
                        Id = VeinFinds,
                        Name = new LocalizationKey("loot.finds.name"),
                        Entries = [new LootTableEntry { Item = Gold, ChancePerMille = 1000 }],
                    },
                ]),
                Professions = new DefinitionCatalog<ProfessionDefinition>([
                    new ProfessionDefinition
                    {
                        Id = Craft,
                        Name = new LocalizationKey("profession.craft.name"),
                        MaxLevel = 3,
                        ExperienceStep = 10,
                    },
                ]),
                GatheringSpots = new DefinitionCatalog<GatheringDefinition>([
                    OneRockSpot(RockVein) with
                    {
                        Profession = Craft,
                        ProfessionExperience = 10,
                    },
                    OneRockSpot(HardVein) with
                    {
                        Tool = Sword,
                        Loot = VeinFinds,
                    },
                ]),
                CraftingStations = new DefinitionCatalog<CraftingStationDefinition>([
                    new CraftingStationDefinition { Id = Forge, Name = new LocalizationKey("station.forge.name") },
                    new CraftingStationDefinition { Id = Loom, Name = new LocalizationKey("station.loom.name") },
                ]),
                Recipes = new DefinitionCatalog<RecipeDefinition>([
                    new RecipeDefinition
                    {
                        Id = ForgePlate,
                        Name = new LocalizationKey("recipe.plate.name"),
                        Station = Forge,
                        Ingredients =
                        [
                            new RecipeMaterial { Item = Rock, Amount = 3 },
                            new RecipeMaterial { Item = Gold, Amount = 2 },
                        ],
                        Results = [new RecipeItem { Item = Plate }],
                    },
                    OneRock(SlowPlate) with
                    {
                        Station = Forge,
                        CraftTicks = 3,
                    },
                    OneRock(HandPlate),
                    OneRock(ToolPlate) with
                    {
                        Tools = [new RecipeItem { Item = Sword }],
                    },
                    OneRock(LuckyPlate) with
                    {
                        Chance = 1,
                    },
                    OneRock(SafePlate) with
                    {
                        Chance = 1,
                        KeepOnFailure = true,
                    },
                    OneRock(PracticePlate) with
                    {
                        Profession = Craft,
                        ProfessionExperience = 10,
                    },
                    OneRock(MasterPlate) with
                    {
                        Profession = Craft,
                        ProfessionLevel = 2,
                    },
                    OneRock(ExpertPlate) with
                    {
                        Conditions = [new LevelCondition(2)],
                    },
                ]),
                VisualEffects = new DefinitionCatalog<VisualEffectDefinition>([
                    new VisualEffectDefinition { Id = Sparkle, Name = new LocalizationKey("effect.sparkle.name") },
                ]),
            },
            CoreSystemTestKit.NewMapCatalog(includeWarpMap: includeWarpMap),
            AssetCatalog.Empty,
            rules ?? Rules(),
            LocalizationSet.Empty
        );
    }

    private static NpcDefinition Spot(ContentId<NpcDefinition> id, ContentId<GatheringDefinition> spot) =>
        new()
        {
            Id = id,
            Name = new LocalizationKey("npc.plain.name"),
            Sprite = CoreSystemTestKit.Asset,
            Behavior = NpcBehavior.Idle,
            Stats = new StatBlock(1, 1, 1, 1, 1),
            Vitals = new Content.Definitions.Stats.Vitals(10, 0, 10, 0),
            AggroRangeTiles = 0,
            MovementSpeed = 0,
            ExperienceReward = 0,
            RespawnSeconds = 0,
            Unattackable = true,
            Gathering = spot,
        };

    private static GatheringDefinition OneRockSpot(ContentId<GatheringDefinition> id) =>
        new()
        {
            Id = id,
            Name = new LocalizationKey("gathering.vein.name"),
            Ticks = 3,
            Results = [new RecipeItem { Item = Rock }],
            Uses = 2,
            BackSeconds = 1,
        };

    private static RecipeDefinition OneRock(ContentId<RecipeDefinition> id) =>
        new()
        {
            Id = id,
            Name = new LocalizationKey("recipe.plate.name"),
            Ingredients = [new RecipeMaterial { Item = Rock }],
            Results = [new RecipeItem { Item = Plate }],
        };

    /// <summary>Creates the game rules the fixtures pin: no regeneration and fast movement.</summary>
    /// <param name="combat">The combat rules, or <see langword="null"/> for the default.</param>
    /// <returns>The composed rule set.</returns>
    internal static GameRules Rules(CombatRules? combat = null) =>
        new(
            new MovementRules(1024, 1024, 3, 2),
            combat ?? GameRules.Default.Combat,
            new VitalsRules(0, 0, 0),
            GameRules.Default.Progression,
            GameRules.Default.Loot,
            GameRules.Default.Shops
        )
        {
            // These fixtures hit players on purpose.
            FairPlay = new FairPlayRules { PlayersCanFight = true, ProtectionSeconds = 0 },
        };

    /// <summary>Builds an inventory whose slots hold the supplied stacks, from slot zero.</summary>
    /// <param name="stacks">The stacks to place, in slot order.</param>
    /// <returns>The inventory value.</returns>
    internal static InventoryState Inventory(params (ContentId<ItemDefinition> Item, int Amount)[] stacks)
    {
        var inventory = InventoryState.Empty;

        for (var index = 0; index < stacks.Length; index++)
        {
            inventory = inventory.WithSlot(index, new ItemStack(stacks[index].Item, stacks[index].Amount));
        }

        return inventory;
    }

    /// <summary>Builds an inventory with the supplied item in every slot, for a full-inventory case.</summary>
    /// <param name="item">The item to fill with.</param>
    /// <param name="slots">How many slots to fill, at most <see cref="InventoryState.Capacity"/>.</param>
    /// <returns>The inventory value.</returns>
    internal static InventoryState Full(ContentId<ItemDefinition> item, int slots = InventoryState.Capacity)
    {
        var inventory = InventoryState.Empty;

        for (var index = 0; index < slots; index++)
        {
            inventory = inventory.WithSlot(index, new ItemStack(item, 1));
        }

        return inventory;
    }

    /// <summary>Creates the zone fixture around a content snapshot.</summary>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="reservations">The trade reservation stub, or <see langword="null"/>.</param>
    /// <param name="handlers">The effect handlers to install, or <see langword="null"/> for the built-ins.</param>
    /// <param name="maxChainDepth">The maximum effect chain depth.</param>
    /// <param name="maxApplicationsPerTick">The maximum effect applications per tick.</param>
    /// <param name="history">The item history journal, or <see langword="null"/> when history is off.</param>
    /// <returns>The zone fixture.</returns>
    internal static InventoryZone NewZone(
        ContentSnapshot content,
        IInventoryReservationQuery? reservations = null,
        EffectHandlerRegistry? handlers = null,
        int maxChainDepth = EffectSystem.DefaultMaxChainDepth,
        int maxApplicationsPerTick = EffectSystem.DefaultMaxApplicationsPerTick,
        Server.History.IItemHistoryJournal? history = null
    ) => new(content, reservations, handlers, maxChainDepth, maxApplicationsPerTick, history);
}

/// <summary>One W4-H zone fixture: the complete core graph plus the inventory domain systems.</summary>
internal sealed class InventoryZone
{
    /// <summary>Initializes the fixture.</summary>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="reservations">The trade reservation stub, or <see langword="null"/>.</param>
    /// <param name="handlers">The effect handlers to install, or <see langword="null"/> for the built-ins.</param>
    /// <param name="maxChainDepth">The maximum effect chain depth.</param>
    /// <param name="maxApplicationsPerTick">The maximum effect applications per tick.</param>
    /// <param name="history">The item history journal, or <see langword="null"/> when history is off.</param>
    internal InventoryZone(
        ContentSnapshot content,
        IInventoryReservationQuery? reservations,
        EffectHandlerRegistry? handlers = null,
        int maxChainDepth = EffectSystem.DefaultMaxChainDepth,
        int maxApplicationsPerTick = EffectSystem.DefaultMaxApplicationsPerTick,
        Server.History.IItemHistoryJournal? history = null
    )
    {
        Banks = new MemoryBankVaults(_ => CoreSystemTestKit.Key(999));
        Content = content;
        World = NewWorld();
        Spatial = new ZoneSpatialIndex();
        Boundary = new BuffersPhaseBoundary(World);
        Random = new ZoneRandomStreams(CoreSystemTestKit.WorldSeed, CoreSystemTestKit.Zone);
        var places = RpgServer.CreateBuiltInPlaces(vaults: Banks);

        ISystem[] systems =
        [
            new MovementSystem(),
            new CombatSystem(places: places),
            new VitalsRegenSystem(),
            new CustomVitalsSystem(),
            new LevelingSystem(),
            new LevelRewardSystem(reservations, history),
            new DeathSystem(),
            new HotbarSystem(),
            new InventorySystem(reservations, history),
            new EffectSystem(
                reservations,
                handlers,
                maxChainDepth,
                maxApplicationsPerTick,
                history: history,
                places: places
            ),
            new EquipmentSystem(reservations),
            new ShopSystem(reservations, history),
            new DialogueSystem(reservations, history, places: places),
            new GatheringSystem(reservations, history),
            new ChatSystem(),
            new EventsStandIn(),
            new BankSystem(Banks, reservations),
            new CraftingSystem(reservations, history),
        ];

        var descriptors = new SystemDescriptor[systems.Length];
        for (var index = 0; index < systems.Length; index++)
        {
            descriptors[index] = systems[index] is IDescribedSystem described
                ? described.CreateDescriptor()
                : SystemDescriptor.FromInstance(systems[index]);
        }

        Graph = SystemGraph.Build(World.Components, descriptors, Boundary);
    }

    /// <summary>The banks, with every player on one account.</summary>
    internal MemoryBankVaults Banks { get; }

    /// <summary>The map every fixture entity stands on.</summary>
    internal static MapId Map => CoreSystemTestKit.Map;

    /// <summary>The pinned content snapshot.</summary>
    internal ContentSnapshot Content { get; }

    /// <summary>The world the systems mutate.</summary>
    internal World World { get; }

    /// <summary>The zone spatial index.</summary>
    internal ZoneSpatialIndex Spatial { get; }

    /// <summary>The phase boundary that owns the buffers.</summary>
    internal BuffersPhaseBoundary Boundary { get; }

    /// <summary>The deterministic random streams.</summary>
    internal ZoneRandomStreams Random { get; }

    /// <summary>The validated scheduler graph.</summary>
    internal SystemGraph Graph { get; }

    /// <summary>Adds a player with the complete W4-H component set.</summary>
    /// <param name="key">The entity key value.</param>
    /// <param name="tile">The spawn tile.</param>
    /// <param name="hp">The current hit points.</param>
    /// <param name="mp">The current magic points.</param>
    /// <param name="inventory">The starting inventory, or <see langword="null"/> for empty.</param>
    /// <param name="equipment">The starting equipment, or <see langword="null"/> for empty.</param>
    /// <param name="hotbar">The starting hotbar, or <see langword="null"/> for empty.</param>
    /// <param name="session">The starting shop session, or <see langword="null"/> for closed.</param>
    /// <param name="experience">The accumulated experience.</param>
    /// <param name="level">The character level.</param>
    /// <param name="endurance">The allocated endurance points.</param>
    /// <param name="intelligence">The allocated intelligence points.</param>
    /// <param name="maxHp">The stored maximum hit points.</param>
    /// <param name="maxMp">The stored maximum magic points.</param>
    /// <returns>The player handle.</returns>
    internal EntityHandle AddPlayer(
        int key,
        TilePosition tile,
        int hp = 100,
        int mp = 50,
        InventoryState? inventory = null,
        EquipmentState? equipment = null,
        HotbarState? hotbar = null,
        ShopSession? session = null,
        long experience = 0,
        int level = 1,
        int endurance = 0,
        int intelligence = 0,
        int maxHp = 100,
        int maxMp = 50
    )
    {
        var handle = World.Create(CoreSystemTestKit.Key(key));
        var rules = Content.Rules;

        World.Add(handle, new Position(Map, tile.ToWorldCenter(), Direction.Right));
        World.Add(handle, CoreSystemTestKit.IdleMovement(rules.Movement.WalkUnitsPerTick));
        World.Add(handle, new VitalPools(hp, mp, maxHp, maxMp));
        World.Add(handle, new PlayerProfile(FixedString64.From("Hero"), InventoryTestKit.HeroClass, 0));
        World.Add(handle, new ProgressionState(experience, level, 0, 0, endurance, intelligence, 0, 0));
        World.Add(handle, inventory ?? InventoryState.Empty);
        World.Add(handle, equipment ?? EquipmentState.Empty);
        World.Add(handle, hotbar ?? HotbarState.Empty);
        World.Add(handle, session ?? default);
        World.Add(handle, default(DialogueSession));
        World.Add(handle, default(BankSession));
        World.Add(handle, default(CraftingSession));
        World.Add(handle, default(CraftingJob));
        World.Add(handle, default(GatheringJob));
        World.Add(handle, default(ProfessionBook));
        World.Add(handle, default(RecipeBook));
        World.Add(handle, default(QuestLog));
        World.Add(handle, new AttackState(EntityHandle.None, 0, rules.Combat.AttackCycleTicks));
        World.Add(handle, new Aggro(EntityHandle.None, 0, 0));
        World.Add(handle, PathFollow.Empty);

        Spatial.Add(handle, new Position(Map, tile.ToWorldCenter(), Direction.Down), collidable: false);
        if (session is { IsOpen: true })
        {
            // An open shop closes unless its keeper stands near the buyer.
            AddNpc(900 + key, tile, InventoryTestKit.Merchant);
        }

        return handle;
    }

    /// <summary>Adds an NPC with the components the domain systems read.</summary>
    /// <param name="key">The entity key value.</param>
    /// <param name="tile">The spawn tile.</param>
    /// <param name="definition">The NPC definition.</param>
    /// <param name="hp">The current hit points.</param>
    /// <param name="map">The map to place the NPC on, or <see langword="null"/> for the primary map.</param>
    /// <returns>The NPC handle.</returns>
    internal EntityHandle AddNpc(
        int key,
        TilePosition tile,
        ContentId<NpcDefinition> definition,
        int hp = 10,
        MapId? map = null
    )
    {
        var handle = World.Create(CoreSystemTestKit.Key(key));
        var rules = Content.Rules;
        var placement = map ?? Map;

        World.Add(handle, new Position(placement, tile.ToWorldCenter(), Direction.Down));
        World.Add(handle, CoreSystemTestKit.IdleMovement(rules.Movement.WalkUnitsPerTick));
        World.Add(handle, new VitalPools(hp, 0, 10, 0));
        World.Add(handle, new NpcState(definition, EntityHandle.None, -1, 0));
        World.Add(handle, new AttackState(EntityHandle.None, 0, rules.Combat.AttackCycleTicks));
        World.Add(handle, new Aggro(EntityHandle.None, 0, 0));
        World.Add(handle, PathFollow.Empty);
        World.Add(handle, new Spawn(definition, tile, 0, 0));
        World.Add(handle, InventoryState.Empty);
        World.Add(handle, EquipmentState.Empty);
        World.Add(handle, HotbarState.Empty);
        World.Add(handle, default(ShopSession));
        World.Add(handle, default(DialogueSession));
        World.Add(handle, default(QuestLog));

        Spatial.Add(handle, new Position(placement, tile.ToWorldCenter(), Direction.Down), collidable: false);
        return handle;
    }

    /// <summary>Adds a command to the buffer the systems consume.</summary>
    /// <typeparam name="T">The command type.</typeparam>
    /// <param name="command">The command value.</param>
    internal void AddCommand<T>(in T command)
        where T : struct => Boundary.Commands.Add(in command);

    /// <summary>Runs one phase and clears the commands the phase consumed.</summary>
    /// <param name="phase">The phase to run.</param>
    /// <param name="tick">The tick number.</param>
    internal void RunPhase(SystemPhase phase, long tick)
    {
        var context = Context(tick);
        Graph.ExecutePhase(phase, in context);
        Boundary.Commands.Clear();
    }

    /// <summary>Runs the simulation and post-simulation phases of a tick in order.</summary>
    /// <param name="tick">The tick number.</param>
    internal void RunGameplay(long tick)
    {
        RunPhase(SystemPhase.Simulation, tick);
        RunPhase(SystemPhase.PostSimulation, tick);
    }

    /// <summary>Reads the events the last completed phase emitted.</summary>
    /// <typeparam name="T">The event type.</typeparam>
    /// <returns>The readable events of that type.</returns>
    internal ReadOnlySpan<T> Events<T>()
        where T : struct => Boundary.Events.Read<T>();

    /// <summary>Stages an event so that the next phase reads it as the previous phase's generation.</summary>
    /// <typeparam name="T">The event type.</typeparam>
    /// <param name="event">The event value.</param>
    internal void StageEvent<T>(in T @event)
        where T : struct
    {
        Boundary.Events.BeginPhase();
        Boundary.Events.Emit(in @event);
        Boundary.Events.EndPhase();
    }

    /// <summary>Builds the tick context shared by the systems of one tick.</summary>
    /// <summary>Creates the tick context the zone runs with.</summary>
    /// <param name="tick">The tick number.</param>
    /// <returns>The tick context.</returns>
    internal SystemContext Context(long tick) =>
        new(
            World,
            Content,
            new TickContext(new Tick(tick), new TickRate(30), CoreSystemTestKit.Revision, CoreSystemTestKit.WorldSeed),
            Spatial,
            Random,
            Boundary.Commands,
            Boundary.Events,
            Boundary.Structural
        );

    /// <summary>Creates a world with every component the graph declares registered.</summary>
    private static World NewWorld()
    {
        return RpgWorld.Create();
    }
}

/// <summary>Stands for the event system, which the bank runs after and which needs a map of its own.</summary>
[System(
    Name = "rpg.events",
    Phase = SystemPhase.Simulation,
    Reads = [],
    Writes = [],
    RunsAfter = ["rpg.dialogue", "rpg.combat", "rpg.custom_vitals", "rpg.level_rewards"],
    Cadence = 1
)]
internal sealed class EventsStandIn : ISystem
{
    /// <inheritdoc />
    public void Execute(in SystemContext context) { }
}

/// <summary>A reservation stub that marks a fixed set of inventory slots as reserved.</summary>
internal sealed class StubReservations : IInventoryReservationQuery
{
    private readonly int[] _slots;

    /// <summary>Creates the stub.</summary>
    /// <param name="slots">The inventory slots that report as reserved.</param>
    internal StubReservations(params int[] slots)
    {
        _slots = slots;
    }

    /// <inheritdoc />
    public bool IsSlotReserved(EntityKey owner, int inventorySlot)
    {
        for (var index = 0; index < _slots.Length; index++)
        {
            if (_slots[index] == inventorySlot)
            {
                return true;
            }
        }

        return false;
    }
}
