using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Localization;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Tests.Definitions;

/// <summary>Deterministic definition factories shared by the content tests.</summary>
internal static class DefinitionTestData
{
    /// <summary>The first class identity used by tests.</summary>
    public static readonly ContentId<ClassDefinition> ClassId = new(Guid.Parse("11111111-1111-1111-1111-111111111111"));

    /// <summary>The second class identity used by tests.</summary>
    public static readonly ContentId<ClassDefinition> OtherClassId = new(
        Guid.Parse("11111111-1111-1111-1111-111111111112")
    );

    /// <summary>The item identity used by tests.</summary>
    public static readonly ContentId<ItemDefinition> ItemId = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));

    /// <summary>The NPC identity used by tests.</summary>
    public static readonly ContentId<NpcDefinition> NpcId = new(Guid.Parse("33333333-3333-3333-3333-333333333333"));

    /// <summary>The shop identity used by tests.</summary>
    public static readonly ContentId<ShopDefinition> ShopId = new(Guid.Parse("44444444-4444-4444-4444-444444444444"));

    /// <summary>The tileset identity used by tests.</summary>
    public static readonly ContentId<TilesetDefinition> TilesetId = new(
        Guid.Parse("55555555-5555-5555-5555-555555555555")
    );

    /// <summary>The dialogue identity used by tests.</summary>
    public static readonly ContentId<DialogueDefinition> DialogueId = new(
        Guid.Parse("99999999-9999-9999-9999-999999999999")
    );

    /// <summary>The quest identity used by tests.</summary>
    public static readonly ContentId<QuestDefinition> QuestId = new(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"));

    /// <summary>The asset identity used by tests.</summary>
    public static readonly AssetId AssetId = new(Guid.Parse("66666666-6666-6666-6666-666666666666"));

    /// <summary>The second asset identity used by tests.</summary>
    public static readonly AssetId OtherAssetId = new(Guid.Parse("66666666-6666-6666-6666-666666666667"));

    /// <summary>The map identity used by tests.</summary>
    public static readonly MapId MapId = new(Guid.Parse("77777777-7777-7777-7777-777777777777"));

    /// <summary>Creates a class definition.</summary>
    /// <param name="id">The identity to use, or <see langword="null"/> for the default.</param>
    /// <returns>A fully populated class definition.</returns>
    public static ClassDefinition CreateClass(ContentId<ClassDefinition>? id = null) =>
        new()
        {
            Id = id ?? ClassId,
            Name = new LocalizationKey("class.warrior.name"),
            Description = new LocalizationKey("class.warrior.description"),
            Sprite = AssetId,
            FemaleSprite = OtherAssetId,
            AllowedGenders = Gender.Unisex,
            BaseStats = new StatBlock(5, 4, 3, 2, 1),
            BaseVitals = new Vitals(100, 50, 100, 50),
            StartingItems = [new ItemStackDefinition(ItemId, 3)],
            StartMap = MapId,
            StartPosition = new TilePosition(10, 20),
            StartDirection = Direction.Down,
        };

    /// <summary>Creates an item definition.</summary>
    /// <param name="id">The identity to use, or <see langword="null"/> for the default.</param>
    /// <returns>A fully populated item definition.</returns>
    public static ItemDefinition CreateItem(ContentId<ItemDefinition>? id = null) =>
        new()
        {
            Id = id ?? ItemId,
            Name = new LocalizationKey("item.potion.name"),
            Icon = AssetId,
            Kind = ItemKind.Consumable,
            Stackable = true,
            MaxStack = 99,
            Price = 25,
            PotionExperience = 15,
            Modifiers = [new AttributeModifier(AttributeKind.Intelligence, 2)],
            Effects = [new HealEffect(30)],
        };

    /// <summary>Creates an NPC definition.</summary>
    /// <param name="id">The identity to use, or <see langword="null"/> for the default.</param>
    /// <returns>A fully populated NPC definition.</returns>
    public static NpcDefinition CreateNpc(ContentId<NpcDefinition>? id = null) =>
        new()
        {
            Id = id ?? NpcId,
            Name = new LocalizationKey("npc.slime.name"),
            Sprite = AssetId,
            Behavior = NpcBehavior.Aggressive,
            Stats = new StatBlock(1, 2, 0, 1, 0),
            Vitals = new Vitals(20, 0, 20, 0),
            AggroRangeTiles = 4,
            MovementSpeed = 8,
            ExperienceReward = 40,
            Dialogue = new LocalizationKey("npc.slime.dialogue"),
            Drops = [new LootEntry(ItemId, 500, 1, 2) { Conditions = [new LevelCondition(2)] }],
            RespawnSeconds = 30,
        };

    /// <summary>Creates a shop definition.</summary>
    /// <param name="id">The identity to use, or <see langword="null"/> for the default.</param>
    /// <returns>A fully populated shop definition.</returns>
    public static ShopDefinition CreateShop(ContentId<ShopDefinition>? id = null) =>
        new()
        {
            Id = id ?? ShopId,
            Name = new LocalizationKey("shop.general.name"),
            Items = [new ShopItem(ItemId, 25, 12)],
        };

    /// <summary>Creates a tileset definition.</summary>
    /// <param name="id">The identity to use, or <see langword="null"/> for the default.</param>
    /// <returns>A fully populated tileset definition.</returns>
    public static TilesetDefinition CreateTileset(ContentId<TilesetDefinition>? id = null) =>
        new()
        {
            Id = id ?? TilesetId,
            Name = new LocalizationKey("tileset.terrain.name"),
            Texture = AssetId,
            TileWidth = 32,
            TileHeight = 32,
            Tiles =
            [
                new TilesetTile(0, 0, 0, 32, 32, false, TileFlags.None),
                new TilesetTile(1, 32, 0, 32, 32, true, TileFlags.FlipX | TileFlags.Autotile),
            ],
        };

    /// <summary>Creates a dialogue definition.</summary>
    /// <param name="id">The identity to use, or <see langword="null"/> for the default.</param>
    /// <returns>A fully populated dialogue definition.</returns>
    public static DialogueDefinition CreateDialogue(ContentId<DialogueDefinition>? id = null) =>
        new()
        {
            Id = id ?? DialogueId,
            Name = new LocalizationKey("dialogue.shop.name"),
            Nodes =
            [
                new DialogueNode
                {
                    Key = "start",
                    Text = new LocalizationKey("dialogue.shop.greeting"),
                    When = new DialogueCondition(QuestId, QuestState.Active, 2),
                    Choices =
                    [
                        new DialogueChoice
                        {
                            Text = new LocalizationKey("dialogue.shop.accept"),
                            When = new DialogueCondition(QuestId, QuestState.Available, 1),
                            Next = "next",
                            StartsQuest = QuestId,
                        },
                        new DialogueChoice
                        {
                            Text = new LocalizationKey("dialogue.shop.leave"),
                            OpensShop = true,
                            FinishesQuest = QuestId,
                        },
                    ],
                },
                new DialogueNode { Key = "next", Text = new LocalizationKey("dialogue.shop.next") },
            ],
        };

    /// <summary>Creates a quest definition.</summary>
    /// <param name="id">The identity to use, or <see langword="null"/> for the default.</param>
    /// <returns>A fully populated quest definition.</returns>
    public static QuestDefinition CreateQuest(ContentId<QuestDefinition>? id = null) =>
        new()
        {
            Id = id ?? QuestId,
            Name = new LocalizationKey("quest.wolves.name"),
            Description = new LocalizationKey("quest.wolves.description"),
            MinLevel = 3,
            Requires = new ContentId<QuestDefinition>(Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb")),
            Objectives = [new QuestObjective(NpcId, null, 3), new QuestObjective(null, ItemId, 2)],
            Experience = 75,
            Rewards = [new ItemStackDefinition(ItemId, 5)],
        };

    /// <summary>Creates an asset descriptor.</summary>
    /// <param name="id">The identity to use, or <see langword="null"/> for the default.</param>
    /// <returns>A fully populated asset descriptor.</returns>
    public static AssetDescriptor CreateAsset(AssetId? id = null) =>
        new(
            id ?? AssetId,
            AssetKind.Animation,
            ContentHash.FromUtf8("content-test-asset"),
            64,
            32,
            16,
            24,
            2,
            [new AnimationFrame(0, 0, 32, 32, 4), new AnimationFrame(32, 0, 32, 32, 6)]
        );
}
