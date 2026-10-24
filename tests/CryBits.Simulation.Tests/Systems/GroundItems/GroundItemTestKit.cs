using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Movement.Steps;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Systems.GroundItems;
using CryBits.Simulation.Systems.Inventory;
using CryBits.Simulation.Tests.Systems.Ai;
using CryBits.Simulation.Tests.Systems.Core;
using CryBits.Simulation.Zones;
using System.Collections.Immutable;
using CombatComponent = CryBits.Simulation.Contracts.Components.Combat;
using ContentVitals = CryBits.Content.Definitions.Vitals;
using MovementComponent = CryBits.Simulation.Contracts.Components.Movement;
using SpawnComponent = CryBits.Simulation.Contracts.Components.Spawn;
using VitalsComponent = CryBits.Simulation.Contracts.Components.Vitals;

namespace CryBits.Simulation.Tests.Systems.GroundItems;

/// <summary>
/// Shared fixtures for the ground-item tests: items, a loot definition, and a global-domain zone.
/// </summary>
internal static class GroundItemTestKit
{
    /// <summary>A stackable material with a five-item stack cap.</summary>
    internal static readonly ContentId<ItemDefinition> Rock =
        new(Guid.Parse("10000000-0000-4000-8000-000000000006"));

    /// <summary>A stackable consumable.</summary>
    internal static readonly ContentId<ItemDefinition> Elixir =
        new(Guid.Parse("10000000-0000-4000-8000-000000000002"));

    /// <summary>The single currency item.</summary>
    internal static readonly ContentId<ItemDefinition> Gold =
        new(Guid.Parse("10000000-0000-4000-8000-000000000001"));

    /// <summary>The NPC identity the loot fixtures use.</summary>
    internal static readonly ContentId<NpcDefinition> Looter =
        new(Guid.Parse("30000000-0000-4000-8000-000000000010"));

    /// <summary>The shop the fixture player can open.</summary>
    internal static readonly ContentId<ShopDefinition> Market =
        new(Guid.Parse("20000000-0000-4000-8000-000000000001"));

    /// <summary>Creates a content snapshot with the fixture items and one lootable NPC.</summary>
    /// <param name="drops">The NPC loot table, or <see langword="null"/> for none.</param>
    /// <param name="lootMultiplierPerMille">The global loot chance multiplier.</param>
    /// <param name="behavior">The behaviour of the fixture NPC.</param>
    /// <param name="movementSpeed">The movement speed of the fixture NPC.</param>
    /// <param name="aggroRangeTiles">The aggro range of the fixture NPC.</param>
    /// <returns>The pinned content snapshot.</returns>
    internal static ContentSnapshot NewContent(
        ImmutableArray<LootEntry>? drops = null,
        int lootMultiplierPerMille = 1000,
        NpcBehavior behavior = NpcBehavior.Idle,
        int movementSpeed = 0,
        int aggroRangeTiles = 0)
    {
        var classes = new DefinitionCatalog<ClassDefinition>(
        [
            new ClassDefinition
            {
                Id = CoreSystemTestKit.ClassId,
                Name = new LocalizationKey("class.hero.name"),
                Sprite = CoreSystemTestKit.Asset,
                AllowedGenders = Gender.Unisex,
                BaseStats = new StatBlock(2, 4, 3, 1, 1),
                BaseVitals = new ContentVitals(100, 50, 100, 50),
                StartMap = CoreSystemTestKit.Map,
                StartPosition = new TilePosition(1, 1),
                StartDirection = Direction.Down,
            },
        ]);

        var items = new DefinitionCatalog<ItemDefinition>(
        [
            new ItemDefinition
            {
                Id = Gold,
                Name = new LocalizationKey("item.gold.name"),
                Icon = CoreSystemTestKit.Asset,
                Kind = ItemKind.Currency,
                Stackable = true,
                MaxStack = 999,
                Price = 1,
            },
            new ItemDefinition
            {
                Id = Elixir,
                Name = new LocalizationKey("item.elixir.name"),
                Icon = CoreSystemTestKit.Asset,
                Kind = ItemKind.Consumable,
                Stackable = true,
                MaxStack = 10,
                Price = 10,
            },
            new ItemDefinition
            {
                Id = Rock,
                Name = new LocalizationKey("item.rock.name"),
                Icon = CoreSystemTestKit.Asset,
                Kind = ItemKind.Material,
                Stackable = true,
                MaxStack = 5,
                Price = 5,
            },
        ]);

        var npcs = new DefinitionCatalog<NpcDefinition>(
        [
            new NpcDefinition
            {
                Id = Looter,
                Name = new LocalizationKey("npc.looter.name"),
                Sprite = CoreSystemTestKit.Asset,
                Behavior = behavior,
                Stats = new StatBlock(1, 1, 1, 1, 1),
                Vitals = new ContentVitals(10, 0, 10, 0),
                AggroRangeTiles = aggroRangeTiles,
                MovementSpeed = movementSpeed,
                ExperienceReward = 0,
                RespawnSeconds = 2,
                Drops = drops ?? [],
            },
        ]);

        var rules = new GameRules(
            new MovementRules(1024, 1024, 3, 2),
            GameRules.Default.Combat,
            new VitalsRules(0, 0, 0),
            GameRules.Default.Progression,
            new LootRules(lootMultiplierPerMille),
            GameRules.Default.Shops);

        return new ContentSnapshot(
            CoreSystemTestKit.Revision,
            ContentSchemaVersion.Current,
            new DefinitionSet(
                classes,
                items,
                npcs,
                DefinitionCatalog<ShopDefinition>.Empty,
                DefinitionCatalog<TilesetDefinition>.Empty),
            AiTestKit.NewMapCatalog(),
            AssetCatalog.Empty,
            rules,
            LocalizationSet.Empty);
    }

    /// <summary>Builds an inventory whose slots hold the supplied stacks from slot zero.</summary>
    internal static InventoryState Inventory(params (ContentId<ItemDefinition> Item, int Amount)[] stacks)
    {
        var inventory = InventoryState.Empty;

        for (var index = 0; index < stacks.Length; index++)
        {
            inventory = inventory.WithSlot(index, new ItemStack(stacks[index].Item, stacks[index].Amount));
        }

        return inventory;
    }

    /// <summary>Builds an inventory that fills every slot with one stack.</summary>
    internal static InventoryState Full(ContentId<ItemDefinition> item, int amount)
    {
        var inventory = InventoryState.Empty;

        for (var index = 0; index < InventoryState.Capacity; index++)
        {
            inventory = inventory.WithSlot(index, new ItemStack(item, amount));
        }

        return inventory;
    }

    /// <summary>Creates a world with every component the ground-item graph declares.</summary>
    internal static World NewWorld()
    {
        var world = new World();
        world.Components.Register<Position>(ComponentId.Position);
        world.Components.Register<MovementComponent>(ComponentId.Movement);
        world.Components.Register<VitalsComponent>(ComponentId.Vitals);
        world.Components.Register<Appearance>(ComponentId.Appearance);
        world.Components.Register<PlayerProfile>(ComponentId.PlayerProfile);
        world.Components.Register<NpcState>(ComponentId.NpcState);
        world.Components.Register<PathFollow>(ComponentId.PathFollow);
        world.Components.Register<Aggro>(ComponentId.Aggro);
        world.Components.Register<CombatComponent>(ComponentId.Combat);
        world.Components.Register<Progression>(ComponentId.Progression);
        world.Components.Register<SpawnComponent>(ComponentId.Spawn);
        world.Components.Register<ZoneTransfer>(ComponentId.ZoneTransfer);
        world.Components.Register<InventoryState>(ComponentId.Inventory);
        world.Components.Register<EquipmentState>(ComponentId.Equipment);
        world.Components.Register<HotbarState>(ComponentId.Hotbar);
        world.Components.Register<ShopSession>(ComponentId.ShopSession);
        world.Components.Register<GroundItem>(ComponentId.GroundItem);
        return world;
    }
}

/// <summary>One ground-item zone: a world, its index, buffers, and the global-domain system.</summary>
internal sealed class GroundZone
{
    /// <summary>Creates the fixture.</summary>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="reservations">The reservation stub, or <see langword="null"/>.</param>
    /// <param name="despawnTicks">The lifetime of a new stack, or a negative value for never.</param>
    internal GroundZone(
        ContentSnapshot content,
        IInventoryReservationQuery? reservations = null,
        int despawnTicks = GroundItemSystem.DefaultDespawnTicks)
    {
        Content = content;
        World = GroundItemTestKit.NewWorld();
        Spatial = new ZoneSpatialIndex();
        Journal = new ReplicationJournal(8);
        Boundary = new BuffersPhaseBoundary(World);
        Random = new ZoneRandomStreams(CoreSystemTestKit.WorldSeed, CoreSystemTestKit.Zone);

        var descriptor = SystemDescriptor.FromInstance(new GroundItemSystem(reservations, despawnTicks));
        Graph = SystemGraph.Build(World.Components, [descriptor], Boundary);
    }

    /// <summary>The pinned content snapshot.</summary>
    internal ContentSnapshot Content { get; }

    /// <summary>The world the system mutates.</summary>
    internal World World { get; }

    /// <summary>The zone spatial index.</summary>
    internal ZoneSpatialIndex Spatial { get; }

    /// <summary>The replication journal.</summary>
    internal ReplicationJournal Journal { get; }

    /// <summary>The phase boundary that owns the buffers.</summary>
    internal BuffersPhaseBoundary Boundary { get; }

    /// <summary>The deterministic random streams.</summary>
    internal ZoneRandomStreams Random { get; }

    /// <summary>The validated scheduler graph.</summary>
    internal SystemGraph Graph { get; }

    /// <summary>Adds a player with the complete W4-H component set.</summary>
    internal EntityHandle AddPlayer(
        int key,
        TilePosition tile,
        InventoryState? inventory = null,
        ShopSession? session = null,
        int hp = 100)
    {
        var handle = World.Create(AiTestKit.Key(key));
        var position = new Position(AiTestKit.Map, tile, MovementKernel.TileCenter(tile), Direction.Down);

        World.Add(handle, position);
        World.Add(handle, AiTestKit.IdleMovement(tile, 1024));
        World.Add(handle, new VitalsComponent(hp, 0, 100, 0));
        World.Add(handle, new PlayerProfile(FixedString64.From("Hero"), CoreSystemTestKit.ClassId, 0));
        World.Add(handle, inventory ?? InventoryState.Empty);
        World.Add(handle, EquipmentState.Empty);
        World.Add(handle, HotbarState.Empty);
        World.Add(handle, session ?? default(ShopSession));
        World.Add(handle, new CombatComponent(EntityHandle.None, 0, 1));
        World.Add(handle, new Aggro(EntityHandle.None, 0, 0));
        World.Add(handle, PathFollow.Empty);
        Spatial.Add(handle, position, collidable: true);
        return handle;
    }

    /// <summary>Adds a lootable NPC at a tile.</summary>
    internal EntityHandle AddNpc(int key, TilePosition tile, ContentId<NpcDefinition> definition)
    {
        var handle = World.Create(AiTestKit.Key(key));
        var position = new Position(AiTestKit.Map, tile, MovementKernel.TileCenter(tile), Direction.Down);

        World.Add(handle, position);
        World.Add(handle, AiTestKit.IdleMovement(tile, 0));
        World.Add(handle, new VitalsComponent(10, 0, 10, 0));
        World.Add(handle, new NpcState(definition, EntityHandle.None, 0, 0));
        World.Add(handle, new SpawnComponent(definition, tile, 2, 0));
        World.Add(handle, new CombatComponent(EntityHandle.None, 0, 1));
        World.Add(handle, new Aggro(EntityHandle.None, 0, 0));
        World.Add(handle, PathFollow.Empty);
        Spatial.Add(handle, position, collidable: true);
        return handle;
    }

    /// <summary>Creates one ground stack directly and indexes it as non-collidable.</summary>
    internal EntityHandle AddGroundItem(
        int key,
        TilePosition tile,
        ContentId<ItemDefinition> item,
        int amount,
        long despawnTick = 0)
    {
        var handle = World.Create(AiTestKit.Key(key));
        var position = new Position(AiTestKit.Map, tile, MovementKernel.TileCenter(tile), Direction.Down);

        World.Add(handle, position);
        World.Add(handle, new GroundItem(item, amount, despawnTick));
        Spatial.Add(handle, position, collidable: false);
        return handle;
    }

    /// <summary>Adds a command to the buffer the system consumes.</summary>
    internal void AddCommand<T>(in T command)
        where T : struct => Boundary.Commands.Add(in command);

    /// <summary>Stages an event so that the next phase reads it as the previous phase's generation.</summary>
    internal void StageEvent<T>(in T @event)
        where T : struct
    {
        Boundary.Events.BeginPhase();
        Boundary.Events.Emit(in @event);
        Boundary.Events.EndPhase();
    }

    /// <summary>Stages several events in one readable generation.</summary>
    internal void StageEvents<T>(params T[] events)
        where T : struct
    {
        Boundary.Events.BeginPhase();
        for (var index = 0; index < events.Length; index++)
        {
            Boundary.Events.Emit(in events[index]);
        }

        Boundary.Events.EndPhase();
    }

    /// <summary>Runs the global-domain phase at a tick.</summary>
    internal void RunPhase(SystemPhase phase, long tick)
    {
        var context = Context(tick);
        Graph.ExecutePhase(phase, in context);
        Boundary.Commands.Clear();
    }

    /// <summary>Reads the events the last completed phase emitted.</summary>
    internal ReadOnlySpan<T> Events<T>()
        where T : struct => Boundary.Events.Read<T>();

    /// <summary>Builds the tick context shared by the systems of one tick.</summary>
    internal SystemContext Context(long tick) =>
        new(
            World,
            Content,
            new TickContext(
                new Tick(tick),
                new TickRate(30),
                CoreSystemTestKit.Revision,
                CoreSystemTestKit.WorldSeed),
            Spatial,
            Journal,
            Random,
            Boundary.Commands,
            Boundary.Events,
            Boundary.Structural);
}
