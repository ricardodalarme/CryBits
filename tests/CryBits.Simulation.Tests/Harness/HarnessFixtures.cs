using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Rules;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Testing.Scenarios;

namespace CryBits.Simulation.Tests.Harness;

/// <summary>
/// The fixture content and the canonical three-hundred-tick scenario of the harness tests.
/// </summary>
/// <remarks>
/// The scenario is deliberately small but complete: two players, one idle combat NPC, one wandering placement
/// NPC, a drop and a pickup, a party formation, a full trade commit, loot from every kill, and a scripted
/// player death and respawn. Every identity is explicit so the fixture is reproducible in any process.
/// </remarks>
internal static class HarnessFixtures
{
    /// <summary>The zone every fixture belongs to.</summary>
    internal static readonly ZoneId Zone = new(Guid.Parse("7f0a1b2c-3d4e-5f60-8a1b-2c3d4e5f6071"));

    /// <summary>The content revision every fixture pins.</summary>
    internal static readonly ContentRevision Revision = new(Guid.Parse("8a1b2c3d-4e5f-4061-9b2c-3d4e5f607182"));

    /// <summary>A second revision used to prove the hash pins the content identity.</summary>
    internal static readonly ContentRevision OtherRevision = new(Guid.Parse("9b2c3d4e-5f60-4172-8c3d-4e5f60718293"));

    /// <summary>The published map of the fixture.</summary>
    internal static readonly MapId Map = new(Guid.Parse("1a2b3c4d-5e6f-4071-82a3-b4c5d6e7f809"));

    /// <summary>The sprite asset the fixture definitions reference.</summary>
    internal static readonly AssetId Asset = new(Guid.Parse("2b3c4d5e-6f70-4182-93b4-c5d6e7f80910"));

    /// <summary>The player class of the fixture.</summary>
    internal static readonly ContentId<ClassDefinition> HeroClass = new(
        Guid.Parse("3c4d5e6f-7081-4293-84c5-d6e7f8091011")
    );

    /// <summary>The currency item.</summary>
    internal static readonly ContentId<ItemDefinition> Gold = new(Guid.Parse("4d5e6f70-8192-43a4-95d6-e7f809101112"));

    /// <summary>The weapon item.</summary>
    internal static readonly ContentId<ItemDefinition> Sword = new(Guid.Parse("5e6f7081-92a3-44b5-86e7-f80910111213"));

    /// <summary>The stackable material the NPC drops.</summary>
    internal static readonly ContentId<ItemDefinition> Rock = new(Guid.Parse("6f708192-a3b4-45c6-97f8-091011121314"));

    /// <summary>The consumable that awards experience.</summary>
    internal static readonly ContentId<ItemDefinition> Potion = new(Guid.Parse("92a3b4c5-d6e7-48f9-8a0b-121314151617"));

    /// <summary>The experience the fixture potion awards, chosen to cross two level thresholds.</summary>
    internal const long PotionExperience = 150;

    /// <summary>
    /// The ground-stack lifetime of the fixture, in ticks. It is short enough for a looted stack to expire
    /// inside the three-hundred-tick window, so the corpus exercises the expiry sweep.
    /// </summary>
    internal const int DefaultGroundItemDespawnTicks = 60;

    /// <summary>The idle NPC the player attacks.</summary>
    internal static readonly ContentId<NpcDefinition> Dummy = new(Guid.Parse("708192a3-b4c5-46d7-8809-101112131415"));

    /// <summary>The wandering NPC the map places.</summary>
    internal static readonly ContentId<NpcDefinition> Wanderer = new(
        Guid.Parse("8192a3b4-c5d6-47e8-990a-111213141516")
    );

    /// <summary>The durable identity of the first player.</summary>
    internal static readonly EntityKey Alice = Key(1);

    /// <summary>The durable identity of the second player.</summary>
    internal static readonly EntityKey Bob = Key(2);

    /// <summary>The durable identity of the combat NPC.</summary>
    internal static readonly EntityKey DummyKey = Key(10);

    /// <summary>The world seed every fixture derives its random streams from.</summary>
    internal const ulong WorldSeed = 0xC0FFEE01UL;

    /// <summary>Creates the fixture content snapshot.</summary>
    /// <param name="revision">The content revision, or <see langword="null"/> for <see cref="Revision"/>.</param>
    /// <param name="schemaVersion">The content schema version, or <see langword="null"/> for the current one.</param>
    /// <returns>The pinned content snapshot.</returns>
    internal static ContentSnapshot Content(
        ContentRevision? revision = null,
        ContentSchemaVersion? schemaVersion = null
    )
    {
        var classes = new DefinitionCatalog<ClassDefinition>([
            new ClassDefinition
            {
                Id = HeroClass,
                Name = new LocalizationKey("class.harness.hero.name"),
                Sprite = Asset,
                AllowedGenders = Gender.Unisex,
                BaseStats = new StatBlock(2, 4, 3, 1, 1),
                BaseVitals = new Vitals(100, 50, 100, 50),
                StartMap = Map,
                StartPosition = new TilePosition(1, 1),
                StartDirection = Direction.Down,
            },
        ]);

        var items = new DefinitionCatalog<ItemDefinition>([
            new ItemDefinition
            {
                Id = Gold,
                Name = new LocalizationKey("item.harness.gold.name"),
                Icon = Asset,
                Kind = ItemKind.Currency,
                Stackable = true,
                MaxStack = 999,
                Price = 1,
            },
            new ItemDefinition
            {
                Id = Sword,
                Name = new LocalizationKey("item.harness.sword.name"),
                Icon = Asset,
                Kind = ItemKind.Equipment,
                Stackable = false,
                MaxStack = 1,
                Price = 100,
                EquipSlot = EquipmentSlot.Weapon,
            },
            new ItemDefinition
            {
                Id = Rock,
                Name = new LocalizationKey("item.harness.rock.name"),
                Icon = Asset,
                Kind = ItemKind.Material,
                Stackable = true,
                MaxStack = 5,
                Price = 5,
            },
            new ItemDefinition
            {
                Id = Potion,
                Name = new LocalizationKey("item.harness.potion.name"),
                Icon = Asset,
                Kind = ItemKind.Consumable,
                Stackable = true,
                MaxStack = 10,
                Price = 25,
                PotionExperience = PotionExperience,
            },
        ]);

        var npcs = new DefinitionCatalog<NpcDefinition>([
            new NpcDefinition
            {
                Id = Dummy,
                Name = new LocalizationKey("npc.harness.dummy.name"),
                Sprite = Asset,
                Behavior = NpcBehavior.Idle,
                Stats = new StatBlock(1, 0, 0, 0, 0),
                Vitals = new Vitals(10, 0, 10, 0),
                AggroRangeTiles = 0,
                MovementSpeed = 0,
                ExperienceReward = 40,
                RespawnSeconds = 1,
                Drops = [new LootEntry(Rock, 1000, 1, 2)],
            },
            new NpcDefinition
            {
                Id = Wanderer,
                Name = new LocalizationKey("npc.harness.wanderer.name"),
                Sprite = Asset,
                Behavior = NpcBehavior.Wander,
                Stats = new StatBlock(1, 1, 1, 1, 1),
                Vitals = new Vitals(20, 0, 20, 0),
                AggroRangeTiles = 0,
                MovementSpeed = 64,
                ExperienceReward = 10,
                RespawnSeconds = 2,
            },
        ]);

        return new ContentSnapshot(
            revision ?? Revision,
            schemaVersion ?? ContentSchemaVersion.Current,
            new DefinitionSet(
                classes,
                items,
                npcs,
                DefinitionCatalog<ShopDefinition>.Empty,
                DefinitionCatalog<TilesetDefinition>.Empty
            ),
            new MapCatalog([NewMap()]),
            AssetCatalog.Empty,
            Rules(),
            LocalizationSet.Empty
        );
    }

    /// <summary>Creates the canonical scenario used by the determinism, replay, and invariant tests.</summary>
    /// <param name="content">The content snapshot, or <see langword="null"/> for the fixture snapshot.</param>
    /// <param name="seed">The world seed.</param>
    /// <param name="ticks">The number of simulated ticks.</param>
    /// <param name="withParty">Whether the scenario forms a party.</param>
    /// <param name="bobGold">The amount of gold the second player starts with.</param>
    /// <param name="groundItemDespawnTicks">The ground-stack lifetime, or zero for no expiry.</param>
    /// <param name="partyIdSeed">The first party identity value of the run.</param>
    /// <param name="tradeIdSeed">The first trade identity value of the run.</param>
    /// <param name="aliceName">The character name of the first player.</param>
    /// <returns>The built scenario.</returns>
    internal static HarnessScenario Scenario(
        ContentSnapshot? content = null,
        ulong seed = WorldSeed,
        int ticks = 300,
        bool withParty = true,
        int bobGold = 5,
        int groundItemDespawnTicks = DefaultGroundItemDespawnTicks,
        ulong partyIdSeed = PartyRegistry.DefaultIdSeed,
        ulong tradeIdSeed = TradeRegistry.DefaultIdSeed,
        string aliceName = "Alice"
    )
    {
        var snapshot = content ?? Content();

        var builder = new HarnessScenarioBuilder(snapshot, seed, Zone, Map)
            .WithTickRate(30)
            .WithTicks(ticks)
            .WithGroundItemDespawnTicks(groundItemDespawnTicks)
            .WithPartyIdSeed(partyIdSeed)
            .WithTradeIdSeed(tradeIdSeed)
            .Player(
                Alice,
                new TilePosition(1, 1),
                aliceName,
                HeroClass,
                inventory: Inventory((Sword, 1), (Rock, 2), (Gold, 10), (Potion, 1))
            )
            .Player(Bob, new TilePosition(1, 2), "Bob", HeroClass, inventory: Inventory((Gold, bobGold)))
            .Npc(DummyKey, new TilePosition(3, 1), Dummy, hp: 10, maxHp: 10, respawnSeconds: 1);

        builder.At(1).Move(Alice, Direction.Right);
        builder.At(2).Move(Alice, Direction.None);
        builder.At(3).Attack(Alice, DummyKey);
        builder.At(20).Drop(Alice, 1, 1);
        builder.At(26).Pickup(Alice, Rock);

        // The consumable is the fixture's only real experience producer: the inventory system emits the award
        // and the leveling system applies it in the post-simulation phase of the same tick.
        builder.At(60).UseItem(Alice, 3);

        if (withParty)
        {
            builder.At(70).PartyInvite(Alice, Bob);
            builder.At(71).PartyAccept(Bob, Alice);
        }

        builder.At(80).TradeInvite(Alice, Bob);
        builder.At(80).TradeAccept(Bob, Alice);
        builder.At(81).TradeOffer(Alice, Bob, 0, 1);
        builder.At(82).TradeOffer(Bob, Alice, 0, 5);
        builder.At(83).TradeConfirm(Alice, Bob);
        builder.At(84).TradeConfirm(Bob, Alice);

        builder.At(100).Move(Bob, Direction.Right);
        builder.At(101).Move(Bob, Direction.None);
        builder.At(110).Move(Bob, Direction.Left);
        builder.At(111).Move(Bob, Direction.None);
        builder.At(150).Kill(Bob);
        builder.At(230).Move(Bob, Direction.Down);
        builder.At(231).Move(Bob, Direction.None);

        for (var tick = 35; tick < ticks; tick += 32)
        {
            builder.At(tick).Attack(Alice, DummyKey);
        }

        return builder.Build();
    }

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

    /// <summary>Creates a deterministic, non-empty entity key.</summary>
    /// <param name="value">The value that identifies the key.</param>
    /// <returns>A non-empty key.</returns>
    internal static EntityKey Key(byte value) => new(new Guid(value, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0));

    /// <summary>Creates the fixture game rules: fast movement and no vital regeneration.</summary>
    private static GameRules Rules() =>
        new(
            new MovementRules(1024, 1024, 3, 2),
            GameRules.Default.Combat,
            new VitalsRules(0, 0, 0),
            GameRules.Default.Progression,
            new LootRules(1000),
            GameRules.Default.Shops
        )
        {
            FairPlay = new FairPlayRules
            {
                PlayersCanFight = true,
                ProtectionSeconds = 0,
                CombatSeconds = 0,
            },
        };

    /// <summary>Creates the single-chunk eight-by-eight fixture map with one wandering placement.</summary>
    private static MapContent NewMap()
    {
        var coordinate = new ChunkCoord(0, 0);
        var chunk = new MapChunk(
            coordinate,
            revision: 1,
            ContentHash.FromUtf8("harness-fixture-chunk"),
            null,
            CollisionMask.Empty,
            []
        );

        var definition = new MapDefinition
        {
            Layers = MapLayer.Defaults,
            Id = Map,
            Zone = Zone,
            Name = new LocalizationKey("map.harness.name"),
            Bounds = new TileRect(0, 0, 8, 8),
            Environment = MapEnvironment.Default,
            AssetPalette = [Asset],
            Chunks = new ChunkIndex([new ChunkEntry(coordinate, chunk.Hash)]),
            Npcs = [new NpcPlacement(Wanderer, new TilePosition(7, 7))],
            Revision = 1,
        };

        return new MapContent(definition, ImmutableDictionary<ChunkCoord, MapChunk>.Empty.Add(coordinate, chunk));
    }
}
