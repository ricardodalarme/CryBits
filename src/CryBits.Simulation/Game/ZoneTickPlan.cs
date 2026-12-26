using CryBits.Core.Ids;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;

namespace CryBits.Simulation.Game;

/// <summary>
/// One zone and the validated execution plan the tick driver runs it with.
/// </summary>
/// <remarks>
/// <para>
/// The graph is bound to the zone's own component registry and the boundary is bound to the zone's own
/// world and buffers (ADR-033): one graph belongs to one zone and is never shared. Bundling the three
/// parts prevents a host from pairing a graph with another zone's boundary, which the graph would reject
/// only after the tick started.
/// </para>
/// <para>
/// The driver never builds a graph, never registers a system, and never pins content itself: the
/// composition root supplies the plans, the zone pins the content at <c>BeginTick</c>, and the driver owns
/// time and ordering only.
/// </para>
/// </remarks>
public sealed class ZoneTickPlan
{
    /// <summary>Creates a plan from an already validated graph and boundary.</summary>
    /// <param name="zone">The zone the plan executes.</param>
    /// <param name="graph">The system graph bound to the zone's world.</param>
    /// <param name="boundary">The phase boundary of the same world.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <remarks>
    /// Prefer <see cref="Create"/> when the graph is not built yet: it builds the boundary from the zone's
    /// world, so the two cannot be paired with another zone's buffers.
    /// </remarks>
    public ZoneTickPlan(ZoneState zone, SystemGraph graph, BuffersPhaseBoundary boundary)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(boundary);

        Zone = zone;
        Graph = graph;
        Boundary = boundary;
    }

    /// <summary>Builds the plan for a zone from its system descriptors.</summary>
    /// <param name="zone">The zone the plan executes.</param>
    /// <param name="systems">The systems to schedule for the zone, in declaration order.</param>
    /// <param name="eventBatch">
    /// The whole-tick event batch to attach to the zone's boundary, or <see langword="null"/> when the host
    /// needs only the last completed phase's facts. A host that replicates events supplies one per zone.
    /// </param>
    /// <returns>A plan whose boundary and graph both belong to the zone's world.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="CryBits.Simulation.Scheduling.SystemGraphException">
    /// The system declarations are invalid.
    /// </exception>
    public static ZoneTickPlan Create(
        ZoneState zone,
        IEnumerable<SystemDescriptor> systems,
        TickEventAccumulator? eventBatch = null)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(systems);

        var boundary = new BuffersPhaseBoundary(zone.World, eventBatch);
        var graph = SystemGraph.Build(zone.World.Components, systems, boundary);
        return new ZoneTickPlan(zone, graph, boundary);
    }

    /// <summary>The zone the plan executes.</summary>
    public ZoneState Zone { get; }

    /// <summary>The system graph bound to <see cref="Zone"/>.</summary>
    public SystemGraph Graph { get; }

    /// <summary>The phase boundary that owns the zone's buffers.</summary>
    public BuffersPhaseBoundary Boundary { get; }

    /// <summary>
    /// The whole-tick event batch of the zone, or <see langword="null"/> when the plan collects no events.
    /// </summary>
    /// <remarks>
    /// The plan builds the boundary, so it is the one place that can attach a
    /// <see cref="TickEventAccumulator"/> to it. A host that fans facts out to observers creates the batch per
    /// zone, passes it to <see cref="Create"/>, and drains it after the zone committed its tick; a host that
    /// only cares about the last phase's facts leaves it <see langword="null"/> and pays nothing.
    /// </remarks>
    public TickEventAccumulator? EventBatch => Boundary.PhaseEvents as TickEventAccumulator;
}

/// <summary>
/// The deterministic set of zone plans the tick driver executes.
/// </summary>
/// <remarks>
/// <para>
/// Zone order is a function of the zone identity only, never of registration order, hash iteration, or
/// dictionary order. Two hosts that build the same set of zones therefore execute the same tick in the
/// same order, which is what makes a cross-host state hash comparable.
/// </para>
/// <para>
/// The registry is immutable after construction and safe to read from the tick thread and from ingress.
/// </para>
/// </remarks>
public interface IZoneTickSource
{
    /// <summary>The zone plans, ordered by ascending zone identity.</summary>
    IReadOnlyList<ZoneTickPlan> Zones { get; }

    /// <summary>Looks up the plan of one zone.</summary>
    /// <param name="zone">The zone identity.</param>
    /// <param name="plan">The plan when the zone is simulated.</param>
    /// <returns><see langword="true"/> when the zone is simulated.</returns>
    bool TryGet(ZoneId zone, out ZoneTickPlan plan);
}

/// <summary>
/// The default zone registry: a sorted, duplicate-free, immutable array of plans.
/// </summary>
public sealed class ZoneTickRegistry : IZoneTickSource
{
    private readonly ZoneTickPlan[] _zones;
    private readonly Dictionary<ZoneId, ZoneTickPlan> _byZone;

    /// <summary>Creates the registry from a plan sequence.</summary>
    /// <param name="plans">The plans to simulate; order is irrelevant because the registry sorts them.</param>
    /// <exception cref="ArgumentNullException"><paramref name="plans"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// A plan is <see langword="null"/> or a zone is declared more than once.
    /// </exception>
    public ZoneTickRegistry(IEnumerable<ZoneTickPlan> plans)
    {
        ArgumentNullException.ThrowIfNull(plans);

        var collected = new List<ZoneTickPlan>();
        foreach (var plan in plans)
        {
            if (plan is null)
            {
                throw new ArgumentException("The plan sequence must not contain null entries.", nameof(plans));
            }

            collected.Add(plan);
        }

        collected.Sort(static (left, right) => left.Zone.Id.CompareTo(right.Zone.Id));

        _byZone = new Dictionary<ZoneId, ZoneTickPlan>(collected.Count);
        for (var i = 0; i < collected.Count; i++)
        {
            if (!_byZone.TryAdd(collected[i].Zone.Id, collected[i]))
            {
                throw new ArgumentException(
                    $"The zone {collected[i].Zone.Id} is declared more than once.",
                    nameof(plans));
            }
        }

        _zones = [.. collected];
    }

    /// <inheritdoc />
    public IReadOnlyList<ZoneTickPlan> Zones => _zones;

    /// <inheritdoc />
    public bool TryGet(ZoneId zone, out ZoneTickPlan plan) => _byZone.TryGetValue(zone, out plan!);
}
