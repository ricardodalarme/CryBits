using System.Buffers.Binary;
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
using CryBits.Contracts.Movement;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Registration;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Snapshots;
using CryBits.Server.Replication.Interest;
using CryBits.Server.Replication.Snapshots;
using CryBits.Server.Sessions.Drain;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Zones;

namespace CryBits.Server.Tests.Replication;

/// <summary>
/// Builds zones, content, entities, observers, and ticks for replication tests.
/// </summary>
/// <remarks>
/// Every helper drives the real zone, journal, interest manager, and builder. A test therefore exercises
/// the bytes and the lifecycle a server would, instead of hand-writing a snapshot the production path can
/// never produce.
/// </remarks>
internal static class ReplicationTestKit
{
    internal static readonly ServerModel BuiltIn = RpgServer.CreateDefaultGame().Server();

    /// <summary>A projection of the built-in gameplay.</summary>
    internal static SnapshotProjection Projection() => new(BuiltIn);

    /// <summary>The component numbers of an encoded component set, in wire order.</summary>
    internal static ushort[] EntryIds(ReadOnlySpan<byte> set)
    {
        var ids = new List<ushort>();
        var offset = 0;
        while (set.Length - offset >= 4)
        {
            var id = BinaryPrimitives.ReadUInt16LittleEndian(set[offset..]);
            var length = BinaryPrimitives.ReadUInt16LittleEndian(set[(offset + 2)..]);
            ids.Add(id);
            offset += 4 + length;
        }

        return [.. ids];
    }

    /// <summary>The zone identity every harness uses by default.</summary>
    internal static readonly ZoneId ZoneId = new(Guid.Parse("11111111-1111-1111-1111-111111111111"));

    /// <summary>The map every entity is placed on by default.</summary>
    internal static readonly MapId Map = new(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"));

    /// <summary>The content revision of the test catalog.</summary>
    internal static readonly ContentRevision Revision = new(Guid.Parse("33333333-3333-3333-3333-333333333333"));

    /// <summary>The sprite asset of the test NPC.</summary>
    internal static readonly AssetId NpcSprite = new(Guid.Parse("44444444-4444-4444-4444-444444444444"));

    /// <summary>The icon asset of the test item.</summary>
    internal static readonly AssetId ItemIcon = new(Guid.Parse("55555555-5555-5555-5555-555555555555"));

    /// <summary>The test NPC definition identity.</summary>
    internal static readonly ContentId<NpcDefinition> NpcId = new(Guid.Parse("66666666-6666-6666-6666-666666666666"));

    /// <summary>The test item definition identity.</summary>
    internal static readonly ContentId<ItemDefinition> ItemId = new(Guid.Parse("77777777-7777-7777-7777-777777777777"));

    /// <summary>Builds the content catalog the projection resolves sprites and icons from.</summary>
    /// <param name="mapChunks">The side length of the open test map, in chunks.</param>
    internal static ContentSnapshot NewContent(int mapChunks = 2)
    {
        var npcs = new DefinitionCatalog<NpcDefinition>([
            new NpcDefinition
            {
                Id = NpcId,
                Name = new LocalizationKey("npc.dummy.name"),
                Sprite = NpcSprite,
                Behavior = NpcBehavior.Idle,
                Stats = StatBlock.Zero,
                Vitals = new Vitals(10, 0, 10, 0),
                AggroRangeTiles = 3,
                MovementSpeed = 32,
                RespawnSeconds = 5,
            },
        ]);

        var items = new DefinitionCatalog<ItemDefinition>([
            new ItemDefinition
            {
                Id = ItemId,
                Name = new LocalizationKey("item.potion.name"),
                Icon = ItemIcon,
                Kind = ItemKind.Consumable,
                Stackable = true,
                MaxStack = 10,
                Price = 10,
            },
        ]);

        return new ContentSnapshot(
            Revision,
            ContentSchemaVersion.Current,
            new DefinitionSet(
                DefinitionCatalog<ClassDefinition>.Empty,
                items,
                npcs,
                DefinitionCatalog<ShopDefinition>.Empty,
                DefinitionCatalog<TilesetDefinition>.Empty
            ),
            OpenMaps(mapChunks),
            AssetCatalog.Empty,
            // These fixtures hit players on purpose.
            GameRules.Default with
            {
                FairPlay = new FairPlayRules { PlayersCanFight = true, ProtectionSeconds = 0 },
            },
            LocalizationSet.Empty
        );
    }

    private static MapCatalog OpenMaps(int mapChunks)
    {
        var chunks = ImmutableDictionary<ChunkCoord, MapChunk>.Empty;
        for (var y = 0; y < mapChunks; y++)
        {
            for (var x = 0; x < mapChunks; x++)
            {
                var coord = new ChunkCoord(x, y);
                chunks = chunks.Add(
                    coord,
                    new MapChunk(
                        coord,
                        1,
                        Core.Hashing.ContentHash.FromUtf8($"open.{coord.X}.{coord.Y}"),
                        TileLayer.Empty,
                        TileLayer.Empty,
                        CollisionMask.Empty
                    )
                );
            }
        }

        var definition = new MapDefinition
        {
            Id = Map,
            Zone = TestData.Zone,
            Name = new LocalizationKey("map.open.name"),
            Bounds = new TileRect(0, 0, mapChunks * ChunkCoord.SizeInTiles, mapChunks * ChunkCoord.SizeInTiles),
            Environment = MapEnvironment.Default,
            Revision = 1,
        };

        return new MapCatalog([new MapContent(definition, chunks)]);
    }

    /// <summary>Creates a zone with every replicated component registered.</summary>
    /// <param name="content">The pinned content; the shared test catalog when omitted.</param>
    /// <param name="zoneId">The zone identity; the shared test identity when omitted.</param>
    /// <param name="copyOf">The map the zone is a copy of; empty for a shared zone.</param>
    internal static ZoneState NewZone(ContentSnapshot? content = null, ZoneId? zoneId = null, MapId copyOf = default)
    {
        var zone = new ZoneState(
            zoneId ?? ZoneId,
            new World(),
            content ?? NewContent(),
            new ZoneSpatialIndex(),
            worldSeed: 7
        )
        {
            CopyOf = copyOf,
        };

        RegisterComponents(zone.World);
        return zone;
    }

    /// <summary>Registers every component the projection can read.</summary>
    /// <param name="world">The world to configure.</param>
    internal static void RegisterComponents(World world) => world.Components.RegisterBuiltInComponents();

    /// <summary>Builds an authoritative placement on a tile.</summary>
    internal static Position Place(int x, int y) =>
        new(Map, WorldPosition.FromTile(new TilePosition(x, y)), Direction.Down);

    /// <summary>Creates a player entity and indexes it in the zone.</summary>
    internal static EntityHandle NewPlayer(ZoneState zone, int x, int y, string name = "Hero", EntityKey? key = null)
    {
        var handle = zone.World.Create(key ?? EntityKey.New());
        _ = zone.World.Add(handle, Place(x, y));
        _ = zone.World.Add(handle, new MovementState(0, MovementMode.Walk, 32, false));
        _ = zone.World.Add(handle, new VitalPools(100, 50, 100, 50));
        _ = zone.World.Add(
            handle,
            new Appearance(new AssetId(Guid.Parse("88888888-8888-8888-8888-888888888888")), 2, 1, 2, 3)
        );
        _ = zone.World.Add(handle, new PlayerProfile(FixedString64.From(name), default, 0));
        _ = zone.World.Add(handle, new ProgressionState(120, 3, 1, 2, 3, 4, 5, 6));
        _ = zone.World.Add(handle, InventoryState.Empty.WithSlot(0, new ItemStack(ItemId, 3)));
        _ = zone.World.Add(handle, EquipmentState.Empty);
        _ = zone.World.Add(handle, HotbarState.Empty);
        _ = zone.World.Add(handle, AreaFriends.Empty);
        _ = zone.World.Add(handle, default(ShownLevel));
        Index(zone, handle);
        return handle;
    }

    /// <summary>Creates a pure visual effect entity and indexes it in the zone.</summary>
    internal static EntityHandle NewEffect(ZoneState zone, int x, int y, EntityKey? key = null)
    {
        var handle = zone.World.Create(key ?? EntityKey.New());
        _ = zone.World.Add(handle, Place(x, y));
        _ = zone.World.Add(
            handle,
            new Appearance(new AssetId(Guid.Parse("99999999-9999-9999-9999-999999999999")), 0, 0, 0, 0)
        );
        Index(zone, handle);
        return handle;
    }

    /// <summary>Creates an NPC entity and indexes it in the zone.</summary>
    internal static EntityHandle NewNpc(
        ZoneState zone,
        int x,
        int y,
        ContentId<NpcDefinition>? definition = null,
        EntityKey? key = null
    )
    {
        var handle = zone.World.Create(key ?? EntityKey.New());
        _ = zone.World.Add(handle, Place(x, y));
        _ = zone.World.Add(handle, new MovementState(0, MovementMode.Walk, 32, false));
        _ = zone.World.Add(handle, new VitalPools(10, 0, 10, 0));
        _ = zone.World.Add(handle, new NpcState(definition ?? NpcId, EntityHandle.None, 0, 0));
        Index(zone, handle);
        return handle;
    }

    /// <summary>Creates a ground-item entity and indexes it in the zone.</summary>
    internal static EntityHandle NewGroundItem(ZoneState zone, int x, int y, EntityKey? key = null)
    {
        var handle = zone.World.Create(key ?? EntityKey.New());
        _ = zone.World.Add(handle, Place(x, y));
        _ = zone.World.Add(handle, new GroundItem(ItemId, 2, 0));
        Index(zone, handle);
        return handle;
    }

    /// <summary>Indexes a placed entity in the zone's spatial index.</summary>
    internal static void Index(ZoneState zone, EntityHandle handle) =>
        zone.Spatial.Add(handle, zone.World.Read<Position>(handle), collidable: false);

    /// <summary>Moves an entity through the world and the spatial index.</summary>
    internal static void Move(ZoneState zone, EntityHandle handle, int x, int y)
    {
        var previous = zone.World.Read<Position>(handle);
        var next = Place(x, y);

        zone.Spatial.Move(handle, previous, next, collidable: false);
        using var writer = zone.World.Write<Position>(handle);
        writer.Value = next;
    }

    /// <summary>Removes an entity from the spatial index and destroys it.</summary>
    internal static void Despawn(ZoneState zone, EntityHandle handle)
    {
        zone.Spatial.Remove(handle);
        _ = zone.World.Destroy(handle);
    }

    /// <summary>Sets the stack in one inventory slot of an entity.</summary>
    internal static void SetInventorySlot(ZoneState zone, EntityHandle handle, int index, int amount)
    {
        using var writer = zone.World.Write<InventoryState>(handle);
        writer.Value = writer.Value.WithSlot(index, new ItemStack(ItemId, amount));
    }

    /// <summary>Sets the current vitals of an entity.</summary>
    internal static void SetVitals(ZoneState zone, EntityHandle handle, int hp)
    {
        using var writer = zone.World.Write<VitalPools>(handle);
        writer.Value = writer.Value with { Hp = hp };
    }

    /// <summary>Creates a session identity from a stable seed.</summary>
    internal static SessionId NewSession(byte seed)
    {
        Span<byte> bytes = stackalloc byte[16];
        bytes.Fill(seed);
        return new SessionId(new Guid(bytes));
    }
}

/// <summary>
/// One zone, one observer, and one builder, driven through real ticks.
/// </summary>
internal sealed class ReplicationHarness
{
    /// <summary>Creates a harness with one player observer at a tile.</summary>
    /// <param name="radiusChunks">The observer's interest radius.</param>
    /// <param name="sessionSeed">The session identity seed.</param>
    /// <param name="content">The pinned content; the shared test catalog when omitted.</param>
    /// <param name="budget">
    /// The snapshot bandwidth budget; a roomy test budget when omitted, so tests of spawn and delta
    /// semantics are not starved by the ADR-075 default packet budget. Packaging tests pass the default
    /// policy budget explicitly.
    /// </param>
    /// <param name="localPlayerKey">The durable key of the observer's player; random when omitted.</param>
    /// <param name="aliasCapacity">The observer's lifetime alias budget.</param>
    /// <param name="flowPolicy">The client-flow policy; the default when omitted.</param>
    /// <param name="game">The game whose components are sent; the built-in gameplay when omitted.</param>
    public ReplicationHarness(
        int radiusChunks = 2,
        byte sessionSeed = 1,
        ContentSnapshot? content = null,
        SnapshotBandwidthPolicy? budget = null,
        EntityKey? localPlayerKey = null,
        int aliasCapacity = InterestManager.DefaultAliasCapacity,
        SnapshotClientFlowPolicy? flowPolicy = null,
        ServerModel? game = null
    )
    {
        Zone = ReplicationTestKit.NewZone(content);
        Content = content ?? ReplicationTestKit.NewContent();
        budget ??= new SnapshotBandwidthPolicy(24 * 1024, 8 * 1024);
        Interest = new InterestManager(new InterestPolicy(radiusChunks, budget: budget), ReplicationTestKit.BuiltIn);
        Interest.RegisterZone(Zone);

        Session = ReplicationTestKit.NewSession(sessionSeed);
        State = new ObserverState();
        State.EnterZone(Zone.Id);

        LocalPlayer = ReplicationTestKit.NewPlayer(Zone, 10, 10, "Observer", localPlayerKey);
        Observer = Interest.RegisterObserver(
            Session,
            Zone.Id,
            LocalPlayer,
            Zone.World.Read<Position>(LocalPlayer),
            aliasCapacity
        );

        Builder = new SnapshotBuilder(
            Zone,
            new SnapshotProjection(game ?? ReplicationTestKit.BuiltIn),
            flowPolicy: flowPolicy
        );
    }

    /// <summary>The zone under test.</summary>
    public ZoneState Zone { get; }

    /// <summary>The content pinned for each tick.</summary>
    public ContentSnapshot Content { get; }

    /// <summary>The interest manager of the zone.</summary>
    public InterestManager Interest { get; }

    /// <summary>The observing session.</summary>
    public SessionId Session { get; }

    /// <summary>The session actor's acknowledgement state.</summary>
    public ObserverState State { get; }

    /// <summary>The observer's tick-side interest and alias state.</summary>
    public ObserverInterest Observer { get; }

    /// <summary>The builder under test.</summary>
    public SnapshotBuilder Builder { get; }

    /// <summary>The observer's own entity.</summary>
    public EntityHandle LocalPlayer { get; }

    /// <summary>The handles returned by the last interest query.</summary>
    public List<EntityHandle> Visible { get; } = [];

    /// <summary>The next simulation tick value.</summary>
    public long NextTick => Zone.Tick.Value + 1;

    /// <summary>Advances one tick, queries interest, and builds a snapshot.</summary>
    /// <param name="mutate">Optional world mutation applied inside the tick.</param>
    /// <returns>The builder outcome.</returns>
    public SnapshotBuildResult Tick(Action<ZoneState>? mutate = null)
    {
        Zone.BeginTick(new Tick(NextTick), Content);
        mutate?.Invoke(Zone);
        Zone.EndTick();

        Sync();
        return Builder.Build(Observer);
    }

    /// <summary>Acknowledges a snapshot sequence through the session actor's handoff.</summary>
    /// <param name="sequence">The snapshot sequence the client acknowledged.</param>
    public void Ack(uint sequence)
    {
        State.AcknowledgeSnapshot(sequence);
        Sync();
    }

    /// <summary>Acknowledges every snapshot the builder produced.</summary>
    public void AckAll()
    {
        if (Builder.TryGetLedger(Session, out var ledger))
        {
            State.AcknowledgeSnapshot(ledger.NextSequence - 1);
        }

        Sync();
    }

    /// <summary>Recomputes the observer's interest set.</summary>
    public void Query()
    {
        _ = Interest.Query(Session, Visible);
    }

    /// <summary>Advances one simulation tick without building a snapshot.</summary>
    public void Advance()
    {
        Zone.BeginTick(new Tick(NextTick), Content);
        Zone.EndTick();
    }

    /// <summary>Returns the current alias of an entity.</summary>
    public WireEntityId AliasOf(EntityHandle handle) =>
        Observer.Aliases.TryGetAlias(handle, out var alias) ? alias : WireEntityId.None;

    /// <summary>Decodes a built snapshot with the W5-D codec.</summary>
    public static SnapshotReadResult Decode(SnapshotBuildResult result) =>
        SnapshotCodec.Read(new System.Buffers.ReadOnlySequence<byte>(result.Payload));

    /// <summary>Hands the acknowledgement watermarks and placement to the observer.</summary>
    public void Sync()
    {
        _ = Interest.SyncFrom(Session, State, Zone.World.Read<Position>(LocalPlayer));
        Query();
    }
}
