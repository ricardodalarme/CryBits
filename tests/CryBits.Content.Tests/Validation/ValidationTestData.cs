using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Spells;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Definitions.Statuses;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Rules;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Tests.Validation;

/// <summary>Deterministic content fixtures shared by the validation tests.</summary>
internal static class ValidationTestData
{
    /// <summary>The revision reported by every fixture snapshot.</summary>
    public static readonly ContentRevision Revision = new(Guid.Parse("c0c0c0c0-c0c0-c0c0-c0c0-c0c0c0c0c0c0"));

    /// <summary>The class identity used by the fixture.</summary>
    public static readonly ContentId<ClassDefinition> ClassId = new(Guid.Parse("11111111-0000-0000-0000-000000000001"));

    /// <summary>The item identity used by the fixture.</summary>
    public static readonly ContentId<ItemDefinition> ItemId = new(Guid.Parse("22222222-0000-0000-0000-000000000002"));

    /// <summary>An item identity that no catalog defines.</summary>
    public static readonly ContentId<ItemDefinition> UnknownItemId = new(
        Guid.Parse("22222222-0000-0000-0000-00000000ffff")
    );

    /// <summary>The NPC identity used by the fixture.</summary>
    public static readonly ContentId<NpcDefinition> NpcId = new(Guid.Parse("33333333-0000-0000-0000-000000000003"));

    /// <summary>An NPC identity that no catalog defines.</summary>
    public static readonly ContentId<NpcDefinition> UnknownNpcId = new(
        Guid.Parse("33333333-0000-0000-0000-00000000ffff")
    );

    /// <summary>The shop identity used by the fixture.</summary>
    public static readonly ContentId<ShopDefinition> ShopId = new(Guid.Parse("44444444-0000-0000-0000-000000000004"));

    /// <summary>A shop identity that no catalog defines.</summary>
    public static readonly ContentId<ShopDefinition> UnknownShopId = new(
        Guid.Parse("44444444-0000-0000-0000-00000000ffff")
    );

    /// <summary>The dialogue identity used by the fixture.</summary>
    public static readonly ContentId<DialogueDefinition> DialogueId = new(
        Guid.Parse("99999999-0000-0000-0000-000000000009")
    );

    /// <summary>A dialogue identity that no catalog defines.</summary>
    public static readonly ContentId<DialogueDefinition> UnknownDialogueId = new(
        Guid.Parse("99999999-0000-0000-0000-00000000ffff")
    );

    /// <summary>The quest identity used by the fixture.</summary>
    public static readonly ContentId<QuestDefinition> QuestId = new(Guid.Parse("aaaaaaaa-0000-0000-0000-00000000000a"));

    /// <summary>A quest identity that no catalog defines.</summary>
    public static readonly ContentId<QuestDefinition> UnknownQuestId = new(
        Guid.Parse("aaaaaaaa-0000-0000-0000-00000000ffff")
    );

    /// <summary>The tileset identity used by the fixture.</summary>
    public static readonly ContentId<TilesetDefinition> TilesetId = new(
        Guid.Parse("55555555-0000-0000-0000-000000000005")
    );

    /// <summary>The class identity that no catalog defines.</summary>
    public static readonly ContentId<ClassDefinition> UnknownClassId = new(
        Guid.Parse("11111111-0000-0000-0000-00000000ffff")
    );

    /// <summary>The avatar asset identity used by the fixture.</summary>
    public static readonly AssetId SpriteAssetId = new(Guid.Parse("66666666-0000-0000-0000-000000000006"));

    /// <summary>The item icon asset identity used by the fixture.</summary>
    public static readonly AssetId IconAssetId = new(Guid.Parse("66666666-0000-0000-0000-000000000007"));

    /// <summary>The tileset texture asset identity used by the fixture.</summary>
    public static readonly AssetId TilesetTextureAssetId = new(Guid.Parse("66666666-0000-0000-0000-000000000008"));

    /// <summary>The map music asset identity used by the fixture.</summary>
    public static readonly AssetId MusicAssetId = new(Guid.Parse("66666666-0000-0000-0000-000000000009"));

    /// <summary>An asset identity that no catalog defines.</summary>
    public static readonly AssetId UnknownAssetId = new(Guid.Parse("66666666-0000-0000-0000-00000000ffff"));

    /// <summary>The first map identity used by the fixture.</summary>
    public static readonly MapId FirstMapId = new(Guid.Parse("77777777-0000-0000-0000-00000000000a"));

    /// <summary>The second map identity used by the fixture.</summary>
    public static readonly MapId SecondMapId = new(Guid.Parse("77777777-0000-0000-0000-00000000000b"));

    /// <summary>A map identity that no catalog defines.</summary>
    public static readonly MapId UnknownMapId = new(Guid.Parse("77777777-0000-0000-0000-00000000ffff"));

    /// <summary>The zone identity used by the fixture maps.</summary>
    public static readonly ZoneId ZoneId = new(Guid.Parse("88888888-0000-0000-0000-00000000000c"));

    /// <summary>The class name key.</summary>
    public static readonly LocalizationKey ClassNameKey = new("class.warrior.name");

    /// <summary>The class description key.</summary>
    public static readonly LocalizationKey ClassDescriptionKey = new("class.warrior.description");

    /// <summary>The item name key.</summary>
    public static readonly LocalizationKey ItemNameKey = new("item.potion.name");

    /// <summary>The NPC name key.</summary>
    public static readonly LocalizationKey NpcNameKey = new("npc.slime.name");

    /// <summary>The NPC dialogue key.</summary>
    public static readonly LocalizationKey NpcDialogueKey = new("npc.slime.dialogue");

    /// <summary>The shop name key.</summary>
    public static readonly LocalizationKey ShopNameKey = new("shop.general.name");

    /// <summary>The dialogue greeting node text key.</summary>
    public static readonly LocalizationKey DialogueGreetingKey = new("dialogue.greeting");

    /// <summary>The dialogue accept choice text key.</summary>
    public static readonly LocalizationKey DialogueAcceptKey = new("dialogue.accept");

    /// <summary>The dialogue leave choice text key.</summary>
    public static readonly LocalizationKey DialogueLeaveKey = new("dialogue.leave");

    /// <summary>The quest name key.</summary>
    public static readonly LocalizationKey QuestNameKey = new("quest.wolves.name");

    /// <summary>The quest description key.</summary>
    public static readonly LocalizationKey QuestDescriptionKey = new("quest.wolves.description");

    /// <summary>The tileset name key.</summary>
    public static readonly LocalizationKey TilesetNameKey = new("tileset.terrain.name");

    /// <summary>The first map name key.</summary>
    public static readonly LocalizationKey FirstMapNameKey = new("map.first.name");

    /// <summary>The second map name key.</summary>
    public static readonly LocalizationKey SecondMapNameKey = new("map.second.name");

    /// <summary>The tile blocked in the first map's only chunk.</summary>
    public static readonly TilePosition FirstMapBlockedTile = new(5, 5);

    /// <summary>The tile blocked in the second map's only chunk.</summary>
    public static readonly TilePosition SecondMapBlockedTile = new(2, 2);

    /// <summary>Creates a snapshot built from the fixture defaults.</summary>
    /// <param name="classes">The class catalog, or <see langword="null"/> for the valid fixture.</param>
    /// <param name="items">The item catalog, or <see langword="null"/> for the valid fixture.</param>
    /// <param name="npcs">The NPC catalog, or <see langword="null"/> for the valid fixture.</param>
    /// <param name="shops">The shop catalog, or <see langword="null"/> for the valid fixture.</param>
    /// <param name="dialogues">The dialogue catalog, or <see langword="null"/> for the valid fixture.</param>
    /// <param name="quests">The quest catalog, or <see langword="null"/> for the valid fixture.</param>
    /// <param name="events">The map events, none by default.</param>
    /// <param name="tilesets">The tileset catalog, or <see langword="null"/> for the valid fixture.</param>
    /// <param name="maps">The map catalog, or <see langword="null"/> for the valid fixture.</param>
    /// <param name="assets">The asset catalog, or <see langword="null"/> for the valid fixture.</param>
    /// <param name="rules">The rules, or <see langword="null"/> for <see cref="GameRules.Default"/>.</param>
    /// <param name="localization">The localization set, or <see langword="null"/> for the fixture keys.</param>
    /// <param name="lootTables">The loot tables, none by default.</param>
    /// <param name="variables">The declared variables, none by default.</param>
    /// <param name="recipes">The recipes; none by default.</param>
    /// <param name="areas">The persistent ground areas, none by default.</param>
    /// <param name="spells">The spells, none by default.</param>
    /// <param name="summons">The summons, none by default.</param>
    /// <param name="statuses">The statuses, none by default.</param>
    /// <returns>A published snapshot carrying the supplied or default content.</returns>
    public static ContentSnapshot CreateSnapshot(
        IEnumerable<ClassDefinition>? classes = null,
        IEnumerable<ItemDefinition>? items = null,
        IEnumerable<NpcDefinition>? npcs = null,
        IEnumerable<ShopDefinition>? shops = null,
        IEnumerable<DialogueDefinition>? dialogues = null,
        IEnumerable<QuestDefinition>? quests = null,
        IEnumerable<EventDefinition>? events = null,
        IEnumerable<TilesetDefinition>? tilesets = null,
        IEnumerable<MapContent>? maps = null,
        IEnumerable<AssetDescriptor>? assets = null,
        GameRules? rules = null,
        LocalizationSet? localization = null,
        IEnumerable<LootTableDefinition>? lootTables = null,
        IEnumerable<VariableDefinition>? variables = null,
        IEnumerable<RecipeDefinition>? recipes = null,
        IEnumerable<AreaDefinition>? areas = null,
        IEnumerable<SpellDefinition>? spells = null,
        IEnumerable<SummonDefinition>? summons = null,
        IEnumerable<StatusDefinition>? statuses = null
    ) =>
        new(
            Revision,
            ContentSchemaVersion.Current,
            new DefinitionSet(
                new DefinitionCatalog<ClassDefinition>(classes ?? [CreateClass()]),
                new DefinitionCatalog<ItemDefinition>(items ?? [CreateItem()]),
                new DefinitionCatalog<NpcDefinition>(npcs ?? [CreateNpc()]),
                new DefinitionCatalog<ShopDefinition>(shops ?? [CreateShop()]),
                new DefinitionCatalog<TilesetDefinition>(tilesets ?? [CreateTileset()])
            )
            {
                Dialogues = new DefinitionCatalog<DialogueDefinition>(dialogues ?? [CreateDialogue()]),
                Quests = new DefinitionCatalog<QuestDefinition>(quests ?? [CreateQuest()]),
                Events = new DefinitionCatalog<EventDefinition>(events ?? []),
                LootTables = new DefinitionCatalog<LootTableDefinition>(lootTables ?? []),
                Variables = new DefinitionCatalog<VariableDefinition>(variables ?? []),
                Recipes = new DefinitionCatalog<RecipeDefinition>(recipes ?? []),
                Areas = new DefinitionCatalog<AreaDefinition>(areas ?? []),
                Spells = new DefinitionCatalog<SpellDefinition>(spells ?? []),
                Summons = new DefinitionCatalog<SummonDefinition>(summons ?? []),
                Statuses = new DefinitionCatalog<StatusDefinition>(statuses ?? []),
                Weathers = new DefinitionCatalog<WeatherDefinition>([
                    new WeatherDefinition { Id = WeatherId, Name = FirstMapNameKey },
                ]),
            },
            new MapCatalog(maps ?? [CreateFirstMap(), CreateSecondMap()]),
            new AssetCatalog(assets ?? CreateAssets()),
            rules ?? GameRules.Default,
            localization ?? CreateLocalization()
        );

    /// <summary>Creates a snapshot whose first map uses an overridden definition.</summary>
    /// <param name="definition">The first map definition to publish.</param>
    /// <param name="chunks">The first map payloads, or <see langword="null"/> for the fixture chunk.</param>
    /// <returns>A snapshot with the fixture second map and the overridden first map.</returns>
    public static ContentSnapshot CreateSnapshotWithFirstMap(
        MapDefinition definition,
        IEnumerable<MapChunk>? chunks = null
    ) => CreateSnapshot(maps: [CreateFirstMap(definition, chunks), CreateSecondMap()]);

    /// <summary>Creates a valid class definition.</summary>
    /// <returns>A class that resolves every reference.</returns>
    public static ClassDefinition CreateClass() =>
        new()
        {
            Id = ClassId,
            Name = ClassNameKey,
            Description = ClassDescriptionKey,
            Sprite = SpriteAssetId,
            AllowedGenders = Gender.Unisex,
            BaseStats = new StatBlock(5, 4, 3, 2, 1),
            BaseVitals = new Vitals(100, 50, 100, 50),
            StartingItems = [new ItemStackDefinition(ItemId, 3)],
            StartMap = FirstMapId,
            StartPosition = new TilePosition(10, 10),
            StartDirection = Direction.Down,
        };

    /// <summary>Creates a valid item definition.</summary>
    /// <returns>An item that resolves its icon.</returns>
    public static ItemDefinition CreateItem() =>
        new()
        {
            Id = ItemId,
            Name = ItemNameKey,
            Icon = IconAssetId,
            Kind = ItemKind.Consumable,
            Stackable = true,
            MaxStack = 99,
            Price = 25,
            PotionExperience = 15,
            Modifiers = [new AttributeModifier(AttributeKind.Intelligence, 2)],
            Effects = [new HealEffect(30)],
        };

    /// <summary>Creates a valid NPC definition.</summary>
    /// <returns>An NPC that resolves its sprite, shop, and drops.</returns>
    public static NpcDefinition CreateNpc() =>
        new()
        {
            Id = NpcId,
            Name = NpcNameKey,
            Sprite = SpriteAssetId,
            Behavior = NpcBehavior.Aggressive,
            Stats = new StatBlock(1, 2, 0, 1, 0),
            Vitals = new Vitals(20, 0, 20, 0),
            AggroRangeTiles = 4,
            MovementSpeed = 8,
            ExperienceReward = 40,
            Dialogue = NpcDialogueKey,
            Conversation = DialogueId,
            Drops = [new LootEntry(ItemId, 500, 1, 2)],
            Shop = ShopId,
            RespawnSeconds = 30,
        };

    /// <summary>Creates a valid shop definition.</summary>
    /// <returns>A shop that resolves its items.</returns>
    public static ShopDefinition CreateShop() =>
        new()
        {
            Id = ShopId,
            Name = ShopNameKey,
            Items = [new ShopItem(ItemId, 25, 12)],
        };

    /// <summary>Creates a valid dialogue definition.</summary>
    /// <returns>A dialogue that resolves its next node and quest references.</returns>
    public static DialogueDefinition CreateDialogue() =>
        new()
        {
            Id = DialogueId,
            Name = LocalizationKey.Empty,
            Nodes =
            [
                new DialogueNode
                {
                    Key = "start",
                    Text = DialogueGreetingKey,
                    Choices =
                    [
                        new DialogueChoice
                        {
                            Text = DialogueAcceptKey,
                            Next = "offer",
                            StartsQuest = QuestId,
                        },
                        new DialogueChoice { Text = DialogueLeaveKey },
                    ],
                },
                new DialogueNode
                {
                    Key = "offer",
                    Text = DialogueGreetingKey,
                    When = new DialogueCondition(QuestId, QuestState.Active, 0),
                    Choices = [new DialogueChoice { Text = DialogueLeaveKey, FinishesQuest = QuestId }],
                },
            ],
        };

    /// <summary>Creates a valid quest definition.</summary>
    /// <returns>A quest that resolves its objective and reward references.</returns>
    public static QuestDefinition CreateQuest() =>
        new()
        {
            Id = QuestId,
            Name = QuestNameKey,
            Description = QuestDescriptionKey,
            MinLevel = 1,
            Objectives = [new QuestObjective(NpcId, null, 3)],
            Experience = 50,
            Rewards = [new ItemStackDefinition(ItemId, 2)],
        };

    /// <summary>Creates a valid tileset definition.</summary>
    /// <returns>A tileset with two unique tiles.</returns>
    public static TilesetDefinition CreateTileset() =>
        new()
        {
            Id = TilesetId,
            Name = TilesetNameKey,
            Texture = TilesetTextureAssetId,
            TileWidth = 32,
            TileHeight = 32,
            Tiles =
            [
                new TilesetTile(0, 0, 0, 32, 32, false, TileFlags.None),
                new TilesetTile(1, 32, 0, 32, 32, true, TileFlags.FlipX | TileFlags.Autotile),
            ],
        };

    /// <summary>Creates the fixture asset catalog.</summary>
    /// <returns>Every asset the fixture content references.</returns>
    public static AssetDescriptor[] CreateAssets() =>
        [
            new(
                SpriteAssetId,
                AssetKind.Animation,
                ContentHash.FromUtf8("sprite"),
                64,
                32,
                16,
                24,
                0,
                [new AnimationFrame(0, 0, 32, 32, 4), new AnimationFrame(32, 0, 32, 32, 6)]
            ),
            new(IconAssetId, AssetKind.Texture, ContentHash.FromUtf8("icon"), 32, 32, 0, 0, 0),
            new(TilesetTextureAssetId, AssetKind.Texture, ContentHash.FromUtf8("tileset"), 256, 256, 0, 0, 0),
            new(MusicAssetId, AssetKind.Music, ContentHash.FromUtf8("music"), 0, 0, 0, 0, 0),
        ];

    /// <summary>The weather the first map names.</summary>
    public static readonly ContentId<WeatherDefinition> WeatherId = new(
        Guid.Parse("5eaa0000-0000-4000-8000-000000000001")
    );

    /// <summary>Creates the first fixture map definition.</summary>
    /// <returns>A definition with one spawn, one NPC placement, and one warp.</returns>
    public static MapDefinition CreateFirstDefinition() =>
        new()
        {
            Id = FirstMapId,
            Zone = ZoneId,
            Layers = MapLayer.Defaults,
            Name = FirstMapNameKey,
            Bounds = new TileRect(0, 0, 64, 64),
            Environment = new MapEnvironment(MusicAssetId, 3, WeatherId, null),
            AssetPalette = [AssetId.Empty, TilesetTextureAssetId],
            Spawns = [new SpawnPoint(1, new TilePosition(10, 10), Direction.Down, SpawnKind.Player)],
            Npcs = [new NpcPlacement(NpcId, new TilePosition(8, 8))],
            Warps =
            [
                new WarpEdge(
                    new TilePosition(12, 12),
                    new WarpTarget(SecondMapId, new TilePosition(1, 1), Direction.Up)
                ),
            ],
            Revision = 1,
        };

    /// <summary>Creates the second fixture map definition.</summary>
    /// <returns>A definition with one spawn and no warps.</returns>
    public static MapDefinition CreateSecondDefinition() =>
        new()
        {
            Id = SecondMapId,
            Zone = ZoneId,
            Layers = MapLayer.Defaults,
            Name = SecondMapNameKey,
            Bounds = new TileRect(0, 0, 32, 32),
            Environment = MapEnvironment.Default,
            AssetPalette = [AssetId.Empty, TilesetTextureAssetId],
            Spawns = [new SpawnPoint(1, new TilePosition(1, 1), Direction.Down, SpawnKind.Player)],
            Revision = 1,
        };

    /// <summary>Creates the first fixture map with its single blocked chunk.</summary>
    /// <param name="definition">The definition to publish, or <see langword="null"/> for the fixture one.</param>
    /// <param name="chunks">The payloads, or <see langword="null"/> for the fixture chunk.</param>
    /// <returns>Published map content whose manifest matches the payloads.</returns>
    public static MapContent CreateFirstMap(MapDefinition? definition = null, IEnumerable<MapChunk>? chunks = null)
    {
        var resolved = definition ?? CreateFirstDefinition();
        return CreateContent(
            resolved,
            chunks ?? [CreateChunkForDefinition(resolved, new ChunkCoord(0, 0), [FirstMapBlockedTile])]
        );
    }

    /// <summary>Creates the second fixture map with its single blocked chunk.</summary>
    /// <param name="definition">The definition to publish, or <see langword="null"/> for the fixture one.</param>
    /// <param name="chunks">The payloads, or <see langword="null"/> for the fixture chunk.</param>
    /// <returns>Published map content whose manifest matches the payloads.</returns>
    public static MapContent CreateSecondMap(MapDefinition? definition = null, IEnumerable<MapChunk>? chunks = null)
    {
        var resolved = definition ?? CreateSecondDefinition();
        return CreateContent(
            resolved,
            chunks ?? [CreateChunkForDefinition(resolved, new ChunkCoord(0, 0), [SecondMapBlockedTile])]
        );
    }

    /// <summary>Publishes map content and derives the manifest from the payloads.</summary>
    /// <param name="definition">The map definition.</param>
    /// <param name="chunks">The chunk payloads.</param>
    /// <returns>Published map content.</returns>
    public static MapContent CreateContent(MapDefinition definition, IEnumerable<MapChunk> chunks)
    {
        var payloads = ImmutableDictionary.CreateBuilder<ChunkCoord, MapChunk>();
        var entries = new List<ChunkEntry>();
        foreach (var chunk in chunks)
        {
            payloads.Add(chunk.Coord, chunk);
            entries.Add(new ChunkEntry(chunk.Coord, chunk.Hash));
        }

        return new MapContent(definition with { Chunks = new ChunkIndex(entries) }, payloads.ToImmutable());
    }

    /// <summary>Creates a chunk payload with the mirror attributes of a definition's authored records.</summary>
    /// <param name="definition">The definition that owns the authored spawns, NPC placements, and warps.</param>
    /// <param name="coord">The chunk coordinate.</param>
    /// <param name="blockedTiles">The global tiles to block in the collision mask.</param>
    /// <param name="ground">The ground layer, or <see langword="null"/> for an empty layer.</param>
    /// <param name="fringe">The fringe layer, or <see langword="null"/> for an empty layer.</param>
    /// <returns>A chunk payload whose attributes mirror the records that fall inside the chunk.</returns>
    public static MapChunk CreateChunkForDefinition(
        MapDefinition definition,
        ChunkCoord coord,
        IEnumerable<TilePosition>? blockedTiles = null,
        TileLayer? ground = null,
        TileLayer? fringe = null
    )
    {
        var attributes = ImmutableDictionary.CreateBuilder<int, TileAttribute>();

        foreach (var spawn in definition.Spawns)
        {
            AddMirror(attributes, coord, spawn.Position, current => current with { Spawn = spawn });
        }

        foreach (var placement in definition.Npcs)
        {
            AddMirror(attributes, coord, placement.Position, current =>
                current with
                {
                    Spawn = new SpawnPoint(0, placement.Position, Direction.Down, SpawnKind.Npc),
                }
            );
        }

        foreach (var warp in definition.Warps)
        {
            AddMirror(attributes, coord, warp.From, current => current with { Warp = warp.Target });
        }

        return CreateChunk(
            coord,
            blockedTiles,
            attributes.Count == 0 ? null : attributes.ToImmutable(),
            ground,
            fringe
        );
    }

    /// <summary>Creates a chunk payload with optional blocked tiles and attributes.</summary>
    /// <param name="coord">The chunk coordinate.</param>
    /// <param name="blockedTiles">The global tiles to block in the collision mask.</param>
    /// <param name="attributes">The sparse attributes, or <see langword="null"/> for none.</param>
    /// <param name="ground">The ground layer, or <see langword="null"/> for an empty layer.</param>
    /// <param name="fringe">The fringe layer, or <see langword="null"/> for an empty layer.</param>
    /// <returns>A chunk payload.</returns>
    public static MapChunk CreateChunk(
        ChunkCoord coord,
        IEnumerable<TilePosition>? blockedTiles = null,
        ImmutableDictionary<int, TileAttribute>? attributes = null,
        TileLayer? ground = null,
        TileLayer? fringe = null
    )
    {
        var collision = CollisionMask.Empty;
        var count = 0;
        if (blockedTiles is not null)
        {
            foreach (var tile in blockedTiles)
            {
                collision = collision.WithBlocked(TileGeometry.LocalX(tile), TileGeometry.LocalY(tile), blocked: true);
                count++;
            }
        }

        var hash = ContentHash.FromUtf8(FormattableString.Invariant($"chunk-{coord.X}-{coord.Y}-{count}"));

        return new MapChunk(
            coord,
            revision: 1,
            hash,
            Tiles(ground ?? TileLayer.Empty, fringe ?? TileLayer.Empty),
            collision,
            attributes
        );
    }

    /// <summary>Creates a complete tile layer whose every tile carries the same asset index and flags.</summary>
    /// <param name="assetIndex">The palette index stored in every tile.</param>
    /// <param name="flags">The flags stored in every tile.</param>
    /// <returns>A complete 32×32 tile layer.</returns>
    public static TileLayer CreateLayer(ushort assetIndex, TileFlags flags = TileFlags.None)
    {
        var indices = ImmutableArray.CreateBuilder<ushort>(TileLayer.Length);
        var sourceX = ImmutableArray.CreateBuilder<ushort>(TileLayer.Length);
        var sourceY = ImmutableArray.CreateBuilder<ushort>(TileLayer.Length);
        var tileFlags = ImmutableArray.CreateBuilder<TileFlags>(TileLayer.Length);

        for (var i = 0; i < TileLayer.Length; i++)
        {
            indices.Add(assetIndex);
            sourceX.Add(0);
            sourceY.Add(0);
            tileFlags.Add(flags);
        }

        return new TileLayer(
            indices.MoveToImmutable(),
            sourceX.MoveToImmutable(),
            sourceY.MoveToImmutable(),
            tileFlags.MoveToImmutable()
        );
    }

    /// <summary>Adds or merges one mirror attribute when the position belongs to the chunk.</summary>
    private static void AddMirror(
        ImmutableDictionary<int, TileAttribute>.Builder attributes,
        ChunkCoord coord,
        TilePosition position,
        Func<TileAttribute, TileAttribute> merge
    )
    {
        if (ChunkCoord.FromTile(position) != coord)
        {
            return;
        }

        var localIndex = TileGeometry.LocalIndex(position);
        var current = attributes.TryGetValue(localIndex, out var attribute) ? attribute : TileAttribute.Empty;
        attributes[localIndex] = merge(current);
    }

    /// <summary>Creates the fallback locale entries every fixture key resolves from.</summary>
    /// <returns>The default <c>en</c> entries.</returns>
    public static ImmutableDictionary<LocalizationKey, string> CreateEntries() =>
        ImmutableDictionary<LocalizationKey, string>
            .Empty.Add(ClassNameKey, "Warrior")
            .Add(ClassDescriptionKey, "A sturdy fighter.")
            .Add(ItemNameKey, "Potion")
            .Add(NpcNameKey, "Slime")
            .Add(NpcDialogueKey, "Squish.")
            .Add(ShopNameKey, "General Store")
            .Add(DialogueGreetingKey, "Well met.")
            .Add(DialogueAcceptKey, "I will help.")
            .Add(DialogueLeaveKey, "Goodbye.")
            .Add(QuestNameKey, "Wolf Hunt")
            .Add(QuestDescriptionKey, "Defeat three wolves.")
            .Add(TilesetNameKey, "Terrain")
            .Add(FirstMapNameKey, "First Map")
            .Add(SecondMapNameKey, "Second Map");

    /// <summary>Creates a localization set from explicit <c>en</c> entries.</summary>
    /// <param name="entries">The entries, or <see langword="null"/> for the fixture entries.</param>
    /// <returns>A localization set whose fallback locale is <c>en</c>.</returns>
    public static LocalizationSet CreateLocalization(ImmutableDictionary<LocalizationKey, string>? entries = null) =>
        new(
            ImmutableDictionary<string, LocalizationCatalog>.Empty.Add(
                "en",
                new LocalizationCatalog("en", entries ?? CreateEntries())
            ),
            "en"
        );

    private static ImmutableSortedDictionary<MapLayerId, TileLayer> Tiles(TileLayer ground, TileLayer? fringe = null) =>
        ImmutableSortedDictionary<MapLayerId, TileLayer>
            .Empty.Add(MapLayer.Defaults[0].Id, ground)
            .Add(MapLayer.Defaults[1].Id, fringe ?? TileLayer.Empty);
}
