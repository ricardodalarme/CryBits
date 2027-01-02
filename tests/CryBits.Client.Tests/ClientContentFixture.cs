using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Spells;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Tests.Scenes;

namespace CryBits.Client.Tests;

/// <summary>A small shared content snapshot with one walkable map and a currency item.</summary>
internal static class ClientContentFixture
{
    public static readonly ContentRevision Revision = new(Guid.Parse("55555555-5555-5555-8555-555555555555"));
    public static readonly MapId Map = SceneFixture.MapId;
    public static readonly ContentId<ItemDefinition> Gold = new(Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"));
    public static readonly ContentId<ItemDefinition> Potion = new(Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb"));
    public static readonly ContentId<ItemDefinition> Sword = new(Guid.Parse("cccccccc-cccc-4ccc-8ccc-cccccccccccc"));
    public static readonly ContentId<ShopDefinition> Shop = new(Guid.Parse("dddddddd-dddd-4ddd-8ddd-dddddddddddd"));
    public static readonly ContentId<NpcDefinition> Merchant = new(Guid.Parse("e1111111-1111-4111-8111-111111111111"));
    public static readonly ContentId<NpcDefinition> Villager = new(Guid.Parse("e2222222-2222-4222-8222-222222222222"));
    public static readonly ContentId<NpcDefinition> Elder = new(Guid.Parse("e3333333-3333-4333-8333-333333333333"));
    public static readonly ContentId<NpcDefinition> Spider = new(Guid.Parse("e4444444-4444-4444-8444-444444444444"));
    public static readonly ContentId<NpcDefinition> Ogre = new(Guid.Parse("e5555555-5555-4555-8555-555555555555"));
    public static readonly ContentId<DialogueDefinition> MerchantDialogue = new(
        Guid.Parse("f1111111-1111-4111-8111-111111111111")
    );
    public static readonly ContentId<QuestDefinition> SpiderQuest = new(
        Guid.Parse("f2222222-2222-4222-8222-222222222222")
    );
    public static readonly ContentId<RarityDefinition> RareRarity = new(
        Guid.Parse("f3333333-3333-4333-8333-333333333333")
    );
    public static readonly ContentId<SpellDefinition> Firebolt = new(
        Guid.Parse("f6666666-6666-4666-8666-666666666666")
    );
    public static readonly ContentId<VitalDefinition> Stamina = new(Guid.Parse("f4444444-4444-4444-8444-444444444444"));
    public static readonly ContentId<ItemCategoryDefinition> WeaponCategory = new(
        Guid.Parse("f5555555-5555-4555-8555-555555555555")
    );

    public static ContentSnapshot Snapshot() =>
        new(
            Revision,
            ContentSchemaVersion.Current,
            new DefinitionSet(
                DefinitionCatalog<ClassDefinition>.Empty,
                new DefinitionCatalog<ItemDefinition>([
                    new ItemDefinition
                    {
                        Id = Gold,
                        Name = new LocalizationKey("item.gold.name"),
                        Icon = AssetId.Empty,
                        Kind = ItemKind.Currency,
                        Stackable = true,
                        MaxStack = 999,
                        Price = 0,
                    },
                ]),
                DefinitionCatalog<NpcDefinition>.Empty,
                DefinitionCatalog<ShopDefinition>.Empty,
                DefinitionCatalog<TilesetDefinition>.Empty
            ),
            new MapCatalog([SceneFixture.Map(Map)]),
            AssetCatalog.Empty,
            GameRules.Default,
            Localization()
        );

    public static ContentSnapshot ItemSnapshot() =>
        new(
            Revision,
            ContentSchemaVersion.Current,
            new DefinitionSet(
                DefinitionCatalog<ClassDefinition>.Empty,
                new DefinitionCatalog<ItemDefinition>([
                    new ItemDefinition
                    {
                        Id = Gold,
                        Name = new LocalizationKey("item.gold.name"),
                        Icon = AssetId.Empty,
                        Kind = ItemKind.Currency,
                        Stackable = true,
                        MaxStack = 999,
                        Price = 0,
                    },
                    new ItemDefinition
                    {
                        Id = Potion,
                        Name = new LocalizationKey("item.potion.name"),
                        Icon = AssetId.Empty,
                        Kind = ItemKind.Consumable,
                        Stackable = true,
                        MaxStack = 20,
                        Price = 15,
                        Effects = [new HealEffect(40)],
                    },
                    new ItemDefinition
                    {
                        Id = Sword,
                        Name = new LocalizationKey("item.sword.name"),
                        Icon = AssetId.Empty,
                        Kind = ItemKind.Equipment,
                        EquipSlot = EquipmentSlot.Weapon,
                        Stackable = false,
                        MaxStack = 1,
                        Price = 60,
                        Modifiers = [new AttributeModifier(AttributeKind.Strength, 4)],
                        Rarity = RareRarity,
                        Category = WeaponCategory,
                    },
                ]),
                DefinitionCatalog<NpcDefinition>.Empty,
                new DefinitionCatalog<ShopDefinition>([
                    new ShopDefinition
                    {
                        Id = Shop,
                        Name = new LocalizationKey("shop.fixture.name"),
                        Items = [new ShopItem(Potion, 15, 7), new ShopItem(Sword, 60, 30)],
                    },
                ]),
                DefinitionCatalog<TilesetDefinition>.Empty
            ) with
            {
                Spells = new DefinitionCatalog<SpellDefinition>([
                    new SpellDefinition
                    {
                        Id = Firebolt,
                        Name = new LocalizationKey("spell.firebolt.name"),
                        Key = "firebolt",
                    },
                ]),
                Rarities = new DefinitionCatalog<RarityDefinition>([
                    new RarityDefinition
                    {
                        Id = RareRarity,
                        Key = "rare",
                        Name = new LocalizationKey("rarity.rare.name"),
                        Color = new LookTint(110, 170, 255),
                    },
                ]),
                Vitals = new DefinitionCatalog<VitalDefinition>([
                    new VitalDefinition
                    {
                        Id = Stamina,
                        Key = "stamina",
                        Name = new LocalizationKey("vital.stamina.name"),
                        Maximum = 100,
                        StartingAmount = 100,
                    },
                ]),
                ItemCategories = new DefinitionCatalog<ItemCategoryDefinition>([
                    new ItemCategoryDefinition
                    {
                        Id = WeaponCategory,
                        Key = "weapon",
                        Name = new LocalizationKey("category.weapon.name"),
                    },
                ]),
            },
            new MapCatalog([SceneFixture.Map(Map)]),
            AssetCatalog.Empty,
            GameRules.Default,
            Localization()
        );

    public static LocalizationSet Localization() =>
        new(
            ImmutableDictionary<string, LocalizationCatalog>.Empty.Add(
                "en",
                new LocalizationCatalog(
                    "en",
                    ImmutableDictionary<LocalizationKey, string>
                        .Empty.Add(new LocalizationKey("map.fixture"), "Village")
                        .Add(new LocalizationKey("item.gold.name"), "Gold")
                        .Add(new LocalizationKey("item.potion.name"), "Potion")
                        .Add(new LocalizationKey("item.sword.name"), "Sword")
                        .Add(new LocalizationKey("rarity.rare.name"), "Rare")
                        .Add(new LocalizationKey("vital.stamina.name"), "Stamina")
                        .Add(new LocalizationKey("category.weapon.name"), "Weapon")
                        .Add(new LocalizationKey("shop.fixture.name"), "General Store")
                        .Add(new LocalizationKey("npc.merchant.name"), "Bruno")
                        .Add(new LocalizationKey("npc.villager.name"), "Lia")
                        .Add(new LocalizationKey("npc.elder.name"), "Tomas")
                        .Add(new LocalizationKey("npc.spider.name"), "Forest spider")
                        .Add(new LocalizationKey("npc.ogre.name"), "Ogre")
                        .Add(new LocalizationKey("npc.villager.line"), "Take a friend with you. Please.")
                        .Add(new LocalizationKey("npc.elder.line"), "Something with one eye lives under the hill.")
                        .Add(
                            new LocalizationKey("dialogue.merchant.start"),
                            "Careful out east. The spiders are hungry."
                        )
                        .Add(new LocalizationKey("dialogue.merchant.trade"), "Trade")
                        .Add(new LocalizationKey("dialogue.merchant.ring"), "Ask about the ring")
                        .Add(new LocalizationKey("dialogue.merchant.bye"), "Goodbye")
                        .Add(new LocalizationKey("dialogue.merchant.ring.text"), "It was my grandmother's.")
                        .Add(new LocalizationKey("dialogue.merchant.back"), "Back")
                        .Add(new LocalizationKey("quest.spiders.name"), "Spider patrol")
                        .Add(new LocalizationKey("quest.spiders.description"), "Clear the road east.")
                )
            ),
            "en"
        );

    /// <summary>A snapshot with a conversation, a single-line NPC, a quest and the content they name.</summary>
    public static ContentSnapshot StorySnapshot(GameRules? rules = null) =>
        new(
            Revision,
            ContentSchemaVersion.Current,
            new DefinitionSet(
                DefinitionCatalog<ClassDefinition>.Empty,
                new DefinitionCatalog<ItemDefinition>([
                    new ItemDefinition
                    {
                        Id = Gold,
                        Name = new LocalizationKey("item.gold.name"),
                        Icon = AssetId.Empty,
                        Kind = ItemKind.Currency,
                        Stackable = true,
                        MaxStack = 999,
                        Price = 0,
                    },
                    new ItemDefinition
                    {
                        Id = Potion,
                        Name = new LocalizationKey("item.potion.name"),
                        Icon = AssetId.Empty,
                        Kind = ItemKind.Consumable,
                        Stackable = true,
                        MaxStack = 20,
                        Price = 15,
                        Effects = [new HealEffect(40)],
                    },
                ]),
                new DefinitionCatalog<NpcDefinition>([
                    Npc(Merchant, "npc.merchant.name", conversation: MerchantDialogue, shop: Shop),
                    Npc(Villager, "npc.villager.name", line: new LocalizationKey("npc.villager.line")),
                    Npc(Elder, "npc.elder.name", line: new LocalizationKey("npc.elder.line")),
                    Npc(Spider, "npc.spider.name", aggressive: true),
                    Npc(Ogre, "npc.ogre.name", aggressive: true) with
                    {
                        Boss = true,
                        Rules =
                        [
                            new BehaviorRule
                            {
                                When = BehaviorWhen.HealthBelow,
                                Value = 66,
                                Do = BehaviorDo.Recover,
                            },
                            new BehaviorRule
                            {
                                When = BehaviorWhen.HealthBelow,
                                Value = 33,
                                Do = BehaviorDo.Recover,
                            },
                        ],
                    },
                ]),
                new DefinitionCatalog<ShopDefinition>([
                    new ShopDefinition
                    {
                        Id = Shop,
                        Name = new LocalizationKey("shop.fixture.name"),
                        Items = [new ShopItem(Potion, 15, 7)],
                    },
                ]),
                DefinitionCatalog<TilesetDefinition>.Empty
            )
            {
                Dialogues = new DefinitionCatalog<DialogueDefinition>([
                    new DialogueDefinition
                    {
                        Id = MerchantDialogue,
                        Name = LocalizationKey.Empty,
                        Nodes =
                        [
                            new DialogueNode
                            {
                                Key = "start",
                                Text = new LocalizationKey("dialogue.merchant.start"),
                                Choices =
                                [
                                    new DialogueChoice
                                    {
                                        Text = new LocalizationKey("dialogue.merchant.trade"),
                                        OpensShop = true,
                                    },
                                    new DialogueChoice
                                    {
                                        Text = new LocalizationKey("dialogue.merchant.ring"),
                                        Next = "ring",
                                    },
                                    new DialogueChoice { Text = new LocalizationKey("dialogue.merchant.bye") },
                                ],
                            },
                            new DialogueNode
                            {
                                Key = "ring",
                                Text = new LocalizationKey("dialogue.merchant.ring.text"),
                                Choices =
                                [
                                    new DialogueChoice
                                    {
                                        Text = new LocalizationKey("dialogue.merchant.back"),
                                        Next = "start",
                                    },
                                    new DialogueChoice { Text = new LocalizationKey("dialogue.merchant.bye") },
                                ],
                            },
                        ],
                    },
                ]),
                Quests = new DefinitionCatalog<QuestDefinition>([
                    new QuestDefinition
                    {
                        Id = SpiderQuest,
                        Name = new LocalizationKey("quest.spiders.name"),
                        Description = new LocalizationKey("quest.spiders.description"),
                        Objectives = [new QuestObjective(Spider, null, 2)],
                        Experience = 50,
                        Rewards = [new ItemStackDefinition(Gold, 25)],
                    },
                ]),
            },
            new MapCatalog([SceneFixture.Map(Map, new ChunkCoord(0, 0))]),
            AssetCatalog.Empty,
            rules ?? GameRules.Default,
            Localization()
        );

    /// <summary>Story content whose chunk (0, 0) has one blocked tile.</summary>
    /// <param name="localX">The chunk-local tile X.</param>
    /// <param name="localY">The chunk-local tile Y.</param>
    public static ContentSnapshot StorySnapshotWithBlockedTile(int localX, int localY)
    {
        var content = StorySnapshot();
        var coord = new ChunkCoord(0, 0);
        var map = SceneFixture.Map(Map, coord);
        if (!map.TryGetChunk(coord, out var original))
        {
            throw new InvalidOperationException("The fixture map has no chunk (0, 0).");
        }

        var blocked = new MapChunk(
            coord,
            original.Revision,
            original.Hash,
            Tiles(original.Layer(MapLayer.Defaults[0].Id), original.Layer(MapLayer.Defaults[1].Id)),
            original.Collision.WithBlocked(localX, localY, true),
            original.Attributes
        );
        var walledMap = new MapContent(
            map.Definition,
            ImmutableDictionary<ChunkCoord, MapChunk>.Empty.Add(coord, blocked)
        );
        return new ContentSnapshot(
            content.Revision,
            content.SchemaVersion,
            content.Definitions,
            new MapCatalog([walledMap]),
            content.Assets,
            content.Rules,
            content.Localization
        );
    }

    private static NpcDefinition Npc(
        ContentId<NpcDefinition> id,
        string name,
        LocalizationKey? line = null,
        ContentId<DialogueDefinition>? conversation = null,
        ContentId<ShopDefinition>? shop = null,
        bool aggressive = false
    ) =>
        new()
        {
            Id = id,
            Name = new LocalizationKey(name),
            Sprite = AssetId.Empty,
            Behavior = aggressive ? NpcBehavior.Aggressive : NpcBehavior.Idle,
            Stats = new StatBlock(5, 5, 5, 5, 5),
            Vitals = new Vitals(40, 0, 40, 0),
            AggroRangeTiles = aggressive ? 5 : 0,
            MovementSpeed = 32,
            Dialogue = line,
            Conversation = conversation,
            Shop = shop,
            RespawnSeconds = 5,
        };

    private static ImmutableSortedDictionary<MapLayerId, TileLayer> Tiles(TileLayer ground, TileLayer? fringe = null) =>
        ImmutableSortedDictionary<MapLayerId, TileLayer>
            .Empty.Add(MapLayer.Defaults[0].Id, ground)
            .Add(MapLayer.Defaults[1].Id, fringe ?? TileLayer.Empty);
}
