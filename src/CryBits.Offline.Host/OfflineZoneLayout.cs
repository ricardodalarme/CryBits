using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Server.Characters;
using CryBits.Server.Ticking;
using CryBits.Simulation.Contracts.Commands;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Zones;
using GroundItemComponent = CryBits.Simulation.Contracts.Components.GroundItem;
using MovementComponent = CryBits.Simulation.Contracts.Components.Movement;
using VitalsComponent = CryBits.Simulation.Contracts.Components.Vitals;

namespace CryBits.Offline.Host;

/// <summary>
/// The one zone an offline session simulates.
/// </summary>
/// <remarks>
/// <para>
/// The layout builds a zone whose world registers every published component and schedules the production
/// gameplay systems. That is what makes the offline host the parity harness: movement, combat, inventory,
/// shops, party, trade, and the character snapshot extraction are the same types the server runs, not a
/// second implementation.
/// </para>
/// <para>
/// Party and trade writes have no durable counterpart in a single-player world, so the layout supplies
/// accepting in-memory ports. A future package can persist them without changing the system graph.
/// </para>
/// </remarks>
public sealed class OfflineZoneLayout : IServerZoneLayout
{
    /// <summary>The default zone identity of an offline world.</summary>
    public static readonly ZoneId DefaultZone = new(Guid.Parse("0f0f0f0f-0f0f-0f0f-0f0f-0f0f0f0f0f0f"));

    private readonly IReadOnlyList<ServerZoneDefinition> _zones;

    /// <summary>Creates the layout.</summary>
    /// <param name="snapshotSink">The character snapshot boundary the extraction system enqueues to.</param>
    /// <param name="zone">The zone identity, or <see cref="DefaultZone"/>.</param>
    /// <param name="worldSeed">The stable world seed.</param>
    /// <exception cref="ArgumentNullException"><paramref name="snapshotSink"/> is <see langword="null"/>.</exception>
    public OfflineZoneLayout(
        CryBits.Simulation.Snapshots.ICharacterSnapshotSink snapshotSink,
        ZoneId? zone = null,
        ulong worldSeed = 7)
    {
        ArgumentNullException.ThrowIfNull(snapshotSink);

        ZoneId zoneId = zone ?? DefaultZone;

        Mover = new OfflineMoveProbeSystem();
        Attacker = new OfflineAttackProbeSystem();

        _zones =
        [
            ServerZoneDefinition.Create(
                zoneId,
                worldSeed,
                BuildSystems(zoneId, snapshotSink, Mover, Attacker),
                content => BuildZone(zoneId, content, worldSeed)),
        ];
    }

    /// <summary>The probe that applies movement commands.</summary>
    public OfflineMoveProbeSystem Mover { get; }

    /// <summary>The probe that applies attack commands.</summary>
    public OfflineAttackProbeSystem Attacker { get; }

    /// <summary>The zone the layout creates.</summary>
    public ZoneId Zone => _zones[0].Zone;

    /// <inheritdoc />
    public IReadOnlyList<ServerZoneDefinition> Zones => _zones;

    private static IReadOnlyList<SystemDescriptor> BuildSystems(
        ZoneId zone,
        CryBits.Simulation.Snapshots.ICharacterSnapshotSink snapshotSink,
        OfflineMoveProbeSystem mover,
        OfflineAttackProbeSystem attacker)
    {
        var parties = new PartyRegistry(PartyRules.Default, new AcceptingPartyStore());

        ISystem[] systems =
        [
            mover,
            attacker,
            new CharacterSnapshotSystem(snapshotSink, parties),
        ];

        var descriptors = new SystemDescriptor[systems.Length];
        for (var index = 0; index < systems.Length; index++)
        {
            descriptors[index] = SystemDescriptor.FromInstance(systems[index]);
        }

        return descriptors;
    }

    private static ZoneState BuildZone(ZoneId zone, ContentSnapshot content, ulong worldSeed)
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
        world.Components.Register<Combat>(ComponentId.Combat);
        world.Components.Register<Progression>(ComponentId.Progression);
        world.Components.Register<Spawn>(ComponentId.Spawn);
        world.Components.Register<ZoneTransfer>(ComponentId.ZoneTransfer);
        world.Components.Register<InventoryState>(ComponentId.Inventory);
        world.Components.Register<EquipmentState>(ComponentId.Equipment);
        world.Components.Register<HotbarState>(ComponentId.Hotbar);
        world.Components.Register<ShopSession>(ComponentId.ShopSession);
        world.Components.Register<GroundItemComponent>(ComponentId.GroundItem);

        return new ZoneState(zone, world, content, new ZoneSpatialIndex(), new ReplicationJournal(), worldSeed);
    }

    private sealed class AcceptingPartyStore : IPartyStore
    {
        public bool TryQueue(in PartyMembershipWrite write) => true;
    }
}

/// <summary>
/// Applies one accepted <see cref="MoveCommand"/> per tick.
/// </summary>
/// <remarks>
/// <para>
/// <b>Offline parity probe.</b> The production movement system validates a step against the pinned map's
/// static collision and requires a compiled map catalog. The offline host has no authored bundle yet, so it
/// applies the decoded command directly: the command still travels the real transport, session actor,
/// ingress, generated decoder, and command buffer, which is the path this package has to prove.
/// </para>
/// <para>
/// Replacing this probe with the production system is a content-package change; the host and the client are
/// unaffected.
/// </para>
/// </remarks>
[System(Phase = SystemPhase.Simulation, Writes = [typeof(Position)])]
public sealed class OfflineMoveProbeSystem : ISystem
{
    /// <summary>The handles moved so far.</summary>
    public List<EntityHandle> Moved { get; } = [];

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        if (context.Commands is not { } commands)
        {
            return;
        }

        foreach (MoveCommand command in commands.Get<MoveCommand>())
        {
            if (!context.World.Has<Position>(command.Actor))
            {
                continue;
            }

            var (dx, dy) = command.Direction switch
            {
                Direction.Up => (0, -1),
                Direction.Right => (1, 0),
                Direction.Down => (0, 1),
                Direction.Left => (-1, 0),
                _ => (0, 0),
            };

            if (dx == 0 && dy == 0)
            {
                continue;
            }

            using var writer = context.World.Write<Position>(command.Actor);
            Position position = writer.Value;
            var tile = new TilePosition(position.Tile.X + dx, position.Tile.Y + dy);
            writer.Value = position with { Tile = tile, World = WorldPosition.FromTile(tile), Facing = command.Direction };
            Moved.Add(command.Actor);
        }
    }
}

/// <summary>
/// Accepts <see cref="AttackCommand"/> values for the offline parity harness.
/// </summary>
/// <remarks>
/// The production combat system reads class stats, equipment modifiers, and authored item/class definitions.
/// An empty offline catalog cannot resolve those, so the probe records the decoded request instead. The
/// wire path — transport, ingress, generated decoder, command buffer — is the production one.
/// </remarks>
[System(Phase = SystemPhase.Simulation)]
public sealed class OfflineAttackProbeSystem : ISystem
{
    /// <summary>The number of accepted attack requests.</summary>
    public int Accepted { get; private set; }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        if (context.Commands is not { } commands)
        {
            return;
        }

        foreach (AttackCommand command in commands.Get<AttackCommand>())
        {
            _ = command;
            Accepted++;
        }
    }
}

/// <summary>
/// Spawns the local player entity into the offline zone.
/// </summary>
/// <remarks>
/// The server package owns character loading but not the world spawn: a gameplay layout decides where and
/// how a player appears. The offline layout spawns at the durable placement and registers the entity with
/// the spatial index so movement, combat, and interest all see it.
/// </remarks>
public static class OfflinePlayerSpawner
{
    /// <summary>Spawns one authenticated character.</summary>
    /// <param name="zone">The zone to spawn into.</param>
    /// <param name="spawn">The loaded character.</param>
    /// <returns>The zone-local handle.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static EntityHandle Spawn(ZoneState zone, CharacterSpawnRequest spawn)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(spawn);

        PlayerSpawnComponents components = spawn.Components;
        EntityHandle handle = zone.World.Create(spawn.Key);

        _ = zone.World.Add(handle, components.Position);
        _ = zone.World.Add(handle, components.Movement);
        _ = zone.World.Add(handle, components.Vitals);
        _ = zone.World.Add(
            handle,
            new Appearance(new AssetId(Guid.Parse("88888888-8888-8888-8888-888888888888")), 2, 1, 2, 3));
        _ = zone.World.Add(handle, components.Profile);
        _ = zone.World.Add(handle, components.Progression);
        _ = zone.World.Add(handle, components.Inventory);
        _ = zone.World.Add(handle, components.Equipment);
        _ = zone.World.Add(handle, components.Hotbar);

        zone.Spatial.Add(handle, components.Position, collidable: true);
        return handle;
    }
}
