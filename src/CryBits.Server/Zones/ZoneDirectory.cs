using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Server.Options;
using CryBits.Server.Replication;
using CryBits.Server.Replication.Events;
using CryBits.Server.Replication.Interest;
using CryBits.Server.Replication.Snapshots;
using CryBits.Server.Saving;
using CryBits.Simulation.Game;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Zones;

/// <summary>
/// The zones the server runs: created from content, rebuilt after a fault, added and closed.
/// </summary>
public sealed class ZoneDirectory : IZoneTickSource, IZoneHost
{
    private readonly IWorldRuntime _world;
    private readonly IContentReadiness _content;
    private readonly InterestManager _interest;
    private readonly TickCharacterPersistence _persistence;
    private readonly ISnapshotService _snapshots;
    private readonly Replicator _replicator;
    private readonly ILogger _logger;

    internal ZoneDirectory(
        IWorldRuntime world,
        IContentReadiness content,
        IZoneLayout layout,
        InterestManager interest,
        TickCharacterPersistence persistence,
        ISnapshotService snapshots,
        Replicator replicator,
        ModuleEventDispatcher moduleEvents,
        ServerOptions options,
        int eventBatchCapacity,
        ILogger logger
    )
    {
        _world = world;
        _content = content;
        _interest = interest;
        _persistence = persistence;
        _snapshots = snapshots;
        _replicator = replicator;
        _logger = logger;
        Game = new GameWorld(
            layout,
            new TickRate(options.TickRate),
            this,
            moduleEvents.RegisterCaptures,
            eventBatchCapacity
        );
    }

    internal GameWorld Game { get; }

    /// <summary>The zones, in deterministic execution order.</summary>
    public IReadOnlyList<ZoneTickPlan> Zones => Game.Zones;

    /// <inheritdoc />
    public bool TryGet(ZoneId zone, out ZoneTickPlan plan) => Game.TryGet(zone, out plan);

    // The layout is static data, but the content snapshot it needs only exists once content is ready.
    internal void EnsureZones()
    {
        if (_content.IsContentReady && _content.Snapshot is { } content && Game.Build(content))
        {
            _logger.LogInformation(
                "Created {ZoneCount} zone(s) against content revision {Revision}.",
                Game.Zones.Count,
                content.Revision.Value
            );
        }
    }

    internal ZoneTickPlan Add(ZoneDefinition definition, ContentSnapshot content) => Game.Open(definition, content);

    // Unloads a zone for good; a map copy that is no longer wanted leaves this way.
    internal void Close(ZoneId id) => Game.Close(id);

    // A faulted zone is discarded and rebuilt fresh from content; a zone that keeps faulting stays closed (ADR-069).
    internal void Restart(ZoneId id, Tick tick)
    {
        switch (Game.Restart(id, tick, _content.Snapshot, out var error))
        {
            case ZoneRestart.Restarted:
                _logger.LogWarning("Zone {ZoneId} restarted from content at tick {Tick}.", id, tick.Value);
                break;
            case ZoneRestart.Closed:
                _logger.LogCritical(
                    "Zone {ZoneId} failed {Count} times within {Seconds} seconds and is closed until the server restarts.",
                    id,
                    GameWorld.MaxZoneFaults,
                    GameWorld.ZoneFaultWindowSeconds
                );
                break;
            default:
                _logger.LogCritical(error, "Zone {ZoneId} could not be rebuilt and is closed.", id);
                break;
        }
    }

    void IZoneHost.Opened(ZoneState zone)
    {
        _ = _world.AdoptZone(zone);
        _replicator.AddZone(zone);
        _interest.RegisterZone(zone);
    }

    void IZoneHost.Closing(ZoneId id)
    {
        // The zone world owns its ground entities, so its stacks cannot stay on the ground: they become
        // released custody overlays that keep the items durable until the next load consumes them.
        _persistence.Ledger.ForgetZoneGround(id);
        _ = _interest.UnregisterZone(id);
        _world.DiscardZone(id);
        _replicator.RemoveZone(id);
        _snapshots.Release(id);
    }
}
