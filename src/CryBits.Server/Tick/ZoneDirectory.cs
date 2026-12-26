using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Server.Interest;
using CryBits.Server.Options;
using CryBits.Server.Persistence;
using CryBits.Server.Replication;
using CryBits.Server.Snapshots;
using CryBits.Server.World;
using CryBits.Simulation.Buffers;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Ticking;

/// <summary>
/// The zones the server runs: created from content, rebuilt after a fault, added and closed.
/// </summary>
public sealed class ZoneDirectory : IZoneTickSource
{
    /// <summary>A zone that fails this often within <see cref="ZoneFaultWindowSeconds"/> is closed.</summary>
    public const int MaxZoneFaults = 3;

    /// <summary>The window over which zone faults are counted, in seconds of ticks.</summary>
    public const int ZoneFaultWindowSeconds = 300;

    private readonly IWorldRuntime _world;
    private readonly IContentReadiness _content;
    private readonly IServerZoneLayout _layout;
    private readonly InterestManager _interest;
    private readonly TickCharacterPersistence _persistence;
    private readonly ISnapshotService _snapshots;
    private readonly Replicator _replicator;
    private readonly ModuleEventDispatcher? _moduleEvents;
    private readonly ServerOptions _options;
    private readonly int _eventBatchCapacity;
    private readonly ILogger _logger;

    internal ZoneDirectory(
        IWorldRuntime world,
        IContentReadiness content,
        IServerZoneLayout layout,
        InterestManager interest,
        TickCharacterPersistence persistence,
        ISnapshotService snapshots,
        Replicator replicator,
        ModuleEventDispatcher? moduleEvents,
        ServerOptions options,
        int eventBatchCapacity,
        ILogger logger)
    {
        _world = world;
        _content = content;
        _layout = layout;
        _interest = interest;
        _persistence = persistence;
        _snapshots = snapshots;
        _replicator = replicator;
        _moduleEvents = moduleEvents;
        _options = options;
        _eventBatchCapacity = eventBatchCapacity;
        _logger = logger;
    }

    private readonly Dictionary<ZoneId, ZoneFaults> _faults = [];

    private ZoneTickRegistry _registry = new([]);
    private bool _zonesBuilt;

    /// <inheritdoc />
    public IReadOnlyList<ZoneTickPlan> Zones => _registry.Zones;

    /// <inheritdoc />
    public bool TryGet(ZoneId zone, out ZoneTickPlan plan) => _registry.TryGet(zone, out plan);

    /// <summary>Validates the declared zone layout before any tick can run.</summary>
    /// <param name="layout">The layout to validate.</param>
    /// <exception cref="ArgumentException">
    /// A zone names no identity, declares no factory, or is declared more than once.
    /// </exception>
    /// <remarks>
    /// Every zone must supply its factory. The bare-world path the world runtime offers registers no
    /// components, so a zone created that way exists for the entry gate but cannot host an entity, be
    /// replicated, or be saved — a failure an operator would see only after a client connected.
    /// </remarks>
    internal static void ValidateLayout(IServerZoneLayout layout)
    {
        var definitions = layout.Zones;
        var seen = new HashSet<ZoneId>(definitions.Count);

        for (var index = 0; index < definitions.Count; index++)
        {
            var definition = definitions[index];

            if (definition.Zone.IsEmpty)
            {
                throw new ArgumentException(
                    "A composed zone definition must name a zone identity.",
                    nameof(layout));
            }

            if (definition.Factory is null)
            {
                throw new ArgumentException(
                    $"The composed zone {definition.Zone} declares no factory. A bare zone registers no components, so it could be entered but never replicated or saved; supply the zone builder that registers the systems' components.",
                    nameof(layout));
            }

            if (!seen.Add(definition.Zone))
            {
                throw new ArgumentException(
                    $"The composed zone {definition.Zone} is declared more than once.",
                    nameof(layout));
            }
        }
    }

    /// <summary>Builds the zones once live content exists.</summary>
    /// <remarks>
    /// A zone pins the content revision it was created with and captures the live one at each
    /// <c>BeginTick</c>, so a revision that lands later changes the next tick instead of the running one.
    /// The registry sorts the plans by identity, which is what makes the tick order host-independent.
    /// </remarks>
    internal void EnsureZones()
    {
        if (_zonesBuilt)
        {
            return;
        }

        var definitions = _layout.Zones;
        if (definitions.Count == 0 || !_content.IsContentReady)
        {
            return;
        }

        var content = _content.Snapshot
            ?? throw new InvalidOperationException("Content reports itself ready but no snapshot is published.");

        var plans = new List<ZoneTickPlan>(definitions.Count);

        for (var index = 0; index < definitions.Count; index++)
        {
            plans.Add(BuildZone(definitions[index], content));
        }

        _registry = new ZoneTickRegistry(plans);
        _zonesBuilt = true;

        _logger.LogInformation(
            "Created {ZoneCount} zone(s) against content revision {Revision}.",
            _registry.Zones.Count,
            content.Revision.Value);
    }

    /// <summary>Builds one more zone and schedules it.</summary>
    internal ZoneTickPlan Add(ServerZoneDefinition definition, ContentSnapshot content)
    {
        var plan = BuildZone(definition, content);
        _registry = new ZoneTickRegistry([.. _registry.Zones, plan]);
        return plan;
    }

    private ZoneTickPlan BuildZone(ServerZoneDefinition definition, ContentSnapshot content)
    {
        // The constructor already refused a definition without a factory, so this is the only path.
        var zone = _world.AdoptZone(definition.Factory!(content));

        // One batch per zone: the plan attaches it to the zone's boundary, so the accumulator captures
        // every phase of that zone's tick and nothing of another zone's.
        var batch = new TickEventAccumulator(_eventBatchCapacity);
        _moduleEvents?.RegisterCaptures(batch);
        var plan = ZoneTickPlan.Create(
            zone,
            definition.ScheduledSystems,
            batch);

        _replicator.AddZone(zone);
        _interest.RegisterZone(zone);
        return plan;
    }

    /// <summary>Closes a zone for good.</summary>
    internal void Close(ZoneId id)
    {
        Discard(id);
        _ = _faults.Remove(id);
    }

    private void Discard(ZoneId id)
    {
        // The zone world owns its ground entities, so its stacks cannot stay on the ground: they become
        // released custody overlays that keep the items durable until the next load consumes them.
        _persistence.Ledger.ForgetZoneGround(id);
        _ = _interest.UnregisterZone(id);
        _world.DiscardZone(id);
        _replicator.RemoveZone(id);
        _snapshots.Release(id);
        _registry = new ZoneTickRegistry(_registry.Zones.Where(plan => plan.Zone.Id != id).ToList());
    }

    /// <summary>
    /// Discards a faulted zone and rebuilds it from content (ADR-069), after its players left it. A zone
    /// that keeps failing is closed.
    /// </summary>
    internal void Restart(ZoneId id, Tick tick)
    {
        Discard(id);

        if (!_faults.TryGetValue(id, out var faults))
        {
            faults = _faults[id] = new ZoneFaults();
        }

        var window = (long)_options.TickRate * ZoneFaultWindowSeconds;
        faults.Recent.Enqueue(tick.Value);
        while (faults.Recent.Peek() <= tick.Value - window)
        {
            _ = faults.Recent.Dequeue();
        }

        if (faults.Recent.Count >= MaxZoneFaults)
        {
            _logger.LogCritical(
                "Zone {ZoneId} failed {Count} times within {Seconds} seconds and is closed until the server restarts.",
                id,
                faults.Recent.Count,
                ZoneFaultWindowSeconds);
        }
        else if (_content.Snapshot is { } content)
        {
            try
            {
                var definition = _layout.Zones.First(candidate => candidate.Zone == id);
                Add(_layout.Rebuild(definition, ++faults.Restarts), content);
                _logger.LogWarning("Zone {ZoneId} restarted from content at tick {Tick}.", id, tick.Value);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                _logger.LogCritical(exception, "Zone {ZoneId} could not be rebuilt and is closed.", id);
            }
        }

    }

    private sealed class ZoneFaults
    {
        public Queue<long> Recent { get; } = new();

        public int Restarts { get; set; }
    }
}
