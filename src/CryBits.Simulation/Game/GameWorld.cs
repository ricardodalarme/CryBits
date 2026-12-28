using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.State;
using CryBits.Simulation.Zones;

namespace CryBits.Simulation.Game;

/// <summary>What the host keeps beside each zone of a <see cref="GameWorld"/>.</summary>
public interface IZoneHost
{
    /// <summary>A zone was built and is about to take part in ticks.</summary>
    /// <param name="zone">The zone.</param>
    void Opened(ZoneState zone);

    /// <summary>A zone is gone; its world must not be read again.</summary>
    /// <param name="zone">The zone identity.</param>
    void Closing(ZoneId zone);
}

/// <summary>What became of a zone after a cancelled tick.</summary>
public enum ZoneRestart
{
    /// <summary>A fresh zone was built from content.</summary>
    Restarted,

    /// <summary>The zone failed too often and stays closed until the process restarts.</summary>
    Closed,

    /// <summary>The fresh zone could not be built; the zone stays closed.</summary>
    Failed,
}

/// <summary>
/// The running zones of one game: built from a layout, ticked, closed and restarted. It has no clock,
/// network or database; a host drives it and supplies the durable side of a tick through
/// <see cref="IZoneEffects"/>.
/// </summary>
/// <remarks>Only the tick thread uses it.</remarks>
public sealed class GameWorld : IZoneTickSource
{
    /// <summary>How many faults within <see cref="ZoneFaultWindowSeconds"/> close a zone (ADR-069).</summary>
    public const int MaxZoneFaults = 3;

    /// <summary>The window the faults of a zone are counted in.</summary>
    public const int ZoneFaultWindowSeconds = 300;

    private readonly IZoneLayout _layout;
    private readonly TickRate _rate;
    private readonly IZoneHost? _host;
    private readonly Action<TickEventAccumulator>? _captures;
    private readonly int _eventBatchCapacity;
    private readonly Dictionary<ZoneId, ZoneFaults> _faults = [];
    private ZoneTickRegistry _registry = new([]);
    private bool _built;

    /// <summary>Creates an empty world over a layout.</summary>
    /// <param name="layout">The zones the game has.</param>
    /// <param name="rate">The authoritative tick rate.</param>
    /// <param name="host">What the host keeps beside each zone, or <see langword="null"/>.</param>
    /// <param name="captures">Registers the facts each zone keeps beyond the built-in ones, or <see langword="null"/>.</param>
    /// <param name="eventBatchCapacity">How many facts of one kind a zone keeps per tick.</param>
    /// <exception cref="ArgumentException">The layout declares an invalid zone.</exception>
    public GameWorld(
        IZoneLayout layout,
        TickRate rate,
        IZoneHost? host = null,
        Action<TickEventAccumulator>? captures = null,
        int eventBatchCapacity = TickEventAccumulator.DefaultCapacity
    )
    {
        ArgumentNullException.ThrowIfNull(layout);
        Validate(layout);
        _layout = layout;
        _rate = rate;
        _host = host;
        _captures = captures;
        _eventBatchCapacity = eventBatchCapacity;
    }

    /// <summary>Gets the running zones, in identity order.</summary>
    public IReadOnlyList<ZoneTickPlan> Zones => _registry.Zones;

    /// <inheritdoc />
    public bool TryGet(ZoneId zone, out ZoneTickPlan plan) => _registry.TryGet(zone, out plan);

    /// <summary>Builds the zones of the layout, once.</summary>
    /// <param name="content">The live content.</param>
    /// <returns><see langword="true"/> when this call built them.</returns>
    /// <exception cref="AggregateException">
    /// A zone could not be built. Every other zone was, and the failed one stays closed.
    /// </exception>
    public bool Build(ContentSnapshot content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (_built || _layout.Zones.Count == 0)
        {
            return false;
        }

        _built = true;
        List<Exception>? failures = null;
        foreach (var definition in _layout.Zones)
        {
            try
            {
                _ = Open(definition, content);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                (failures ??= []).Add(
                    new InvalidOperationException($"The zone {definition.Zone} could not be built.", exception)
                );
            }
        }

        return failures is null ? true : throw new AggregateException(failures);
    }

    /// <summary>Builds one more zone.</summary>
    /// <param name="definition">The zone.</param>
    /// <param name="content">The live content.</param>
    /// <returns>The zone with its graph and boundary.</returns>
    public ZoneTickPlan Open(ZoneDefinition definition, ContentSnapshot content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var zone = definition.Factory!(content);

        // One batch per zone, so it holds every phase of that zone's tick and nothing of another zone's.
        var batch = new TickEventAccumulator(_eventBatchCapacity);
        _captures?.Invoke(batch);
        var plan = ZoneTickPlan.Create(zone, definition.ScheduledSystems, batch);
        ZoneTickPlan[] plans = [.. _registry.Zones, plan];
        var registry = new ZoneTickRegistry(plans);
        _host?.Opened(zone);
        _registry = registry;
        return plan;
    }

    /// <summary>Closes a zone for good and forgets its faults.</summary>
    /// <param name="zone">The zone identity.</param>
    public void Close(ZoneId zone)
    {
        Discard(zone);
        _ = _faults.Remove(zone);
    }

    /// <summary>Discards a zone whose tick was cancelled and builds a fresh one from content (ADR-069).</summary>
    /// <param name="zone">The zone identity.</param>
    /// <param name="tick">The tick that failed.</param>
    /// <param name="content">The live content, or <see langword="null"/> when there is none.</param>
    /// <param name="error">Why the fresh zone could not be built.</param>
    /// <returns>What became of the zone.</returns>
    public ZoneRestart Restart(ZoneId zone, Tick tick, ContentSnapshot? content, out Exception? error)
    {
        error = null;
        Discard(zone);
        if (!_faults.TryGetValue(zone, out var faults))
        {
            faults = _faults[zone] = new ZoneFaults();
        }

        var window = (long)_rate.Hertz * ZoneFaultWindowSeconds;
        faults.Recent.Enqueue(tick.Value);
        while (faults.Recent.Peek() <= tick.Value - window)
        {
            _ = faults.Recent.Dequeue();
        }

        if (faults.Recent.Count >= MaxZoneFaults || content is null)
        {
            return ZoneRestart.Closed;
        }

        try
        {
            var definition = _layout.Zones.First(candidate => candidate.Zone == zone);
            _ = Open(_layout.Rebuild(definition, ++faults.Restarts), content);
            return ZoneRestart.Restarted;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            error = exception;
            return ZoneRestart.Failed;
        }
    }

    /// <summary>Queues a command for a zone's next tick.</summary>
    /// <typeparam name="T">The command type.</typeparam>
    /// <param name="zone">The zone identity.</param>
    /// <param name="command">The command.</param>
    /// <returns><see langword="false"/> when the zone is not running.</returns>
    public bool Submit<T>(ZoneId zone, in T command)
        where T : struct
    {
        if (!TryGet(zone, out var plan))
        {
            return false;
        }

        plan.Boundary.Commands.Add(in command);
        return true;
    }

    /// <summary>
    /// Runs every zone for one tick and restarts those whose tick was cancelled. A host that works between
    /// the commit of one zone and the next runs <see cref="ZoneTick"/> itself.
    /// </summary>
    /// <param name="tick">The tick.</param>
    /// <param name="content">The live content.</param>
    /// <param name="effects">The durable side of the tick, or <see langword="null"/> when there is none.</param>
    /// <param name="shared">The state outside the zones that a cancelled tick must not keep writes in.</param>
    /// <returns>The zones whose tick was cancelled, with why.</returns>
    public IReadOnlyList<(ZoneId Zone, ZoneFault Fault)> Step(
        Tick tick,
        ContentSnapshot content,
        IZoneEffects? effects = null,
        IReadOnlyList<ITickUndo>? shared = null
    )
    {
        ArgumentNullException.ThrowIfNull(content);
        List<(ZoneId Zone, ZoneFault Fault)> faults = [];
        foreach (var plan in Zones)
        {
            var context = TickContext.Create(tick, _rate, content.Revision, plan.Zone.WorldSeed);
            if (!ZoneTick.TryRun(plan, in context, content, effects, out var fault, shared))
            {
                faults.Add((plan.Zone.Id, fault));
            }
        }

        foreach (var (zone, _) in faults)
        {
            _ = Restart(zone, tick, content, out _);
        }

        return faults;
    }

    /// <summary>The fingerprint of the zones and of the state that belongs to no entity.</summary>
    /// <param name="states">The captured states of the world.</param>
    /// <returns>The hash.</returns>
    public ulong StateHash(SavedStates states) => ZoneStateHash.Compute(Zones, states);

    private static void Validate(IZoneLayout layout)
    {
        var seen = new HashSet<ZoneId>();
        foreach (var definition in layout.Zones)
        {
            if (definition.Zone.IsEmpty)
            {
                throw new ArgumentException("A composed zone definition must name a zone identity.", nameof(layout));
            }

            if (definition.Factory is null)
            {
                throw new ArgumentException(
                    $"The composed zone {definition.Zone} declares no factory. A bare zone registers no components, so it could be entered but never replicated or saved; supply the zone builder that registers the systems' components.",
                    nameof(layout)
                );
            }

            if (!seen.Add(definition.Zone))
            {
                throw new ArgumentException(
                    $"The composed zone {definition.Zone} is declared more than once.",
                    nameof(layout)
                );
            }
        }
    }

    private void Discard(ZoneId zone)
    {
        _host?.Closing(zone);
        _registry = new ZoneTickRegistry(_registry.Zones.Where(plan => plan.Zone.Id != zone));
    }

    private sealed class ZoneFaults
    {
        public Queue<long> Recent { get; } = new();

        public int Restarts { get; set; }
    }
}
