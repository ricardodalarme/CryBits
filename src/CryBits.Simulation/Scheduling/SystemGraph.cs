using System.Collections.ObjectModel;
using System.Text;
using CryBits.Simulation.Ecs;

namespace CryBits.Simulation.Scheduling;

/// <summary>
/// The validated execution plan of a set of systems.
/// </summary>
/// <remarks>
/// <para>
/// A graph is built once, at startup, and then executed once per tick. <see cref="Build"/> rejects the
/// declarations that would make the plan non-deterministic: duplicate systems, unknown component types,
/// ordering constraints that cross a phase, cycles, and two writers of the same component without an
/// ordering path between them. A read-after-write pair without an ordering path is legal and is exposed
/// through <see cref="ReadWriteHazards"/> rather than rejected; see <see cref="SystemHazard"/>.
/// </para>
/// <para>
/// Phases always execute in the fixed order <see cref="SystemPhase.Ingress"/>,
/// <see cref="SystemPhase.PreSimulation"/>, <see cref="SystemPhase.Simulation"/>,
/// <see cref="SystemPhase.PostSimulation"/>, <see cref="SystemPhase.GlobalDomain"/>,
/// <see cref="SystemPhase.Replication"/>, and <see cref="SystemPhase.Persistence"/>. Within a phase the
/// plan runs in topological order, ties broken by system type full name ordinal (which extends the simple
/// name comparison when two containers declare the same simple name) and then by declaration order.
/// The result is independent of the order descriptors were registered in.
/// </para>
/// <para>
/// A graph is bound to the component registry it was built against. One graph belongs to one zone/world;
/// its system instances must be stateless between ticks or owned per zone, because the same instance is
/// shared by every tick of that graph and by no other graph. <see cref="Execute"/> and
/// <see cref="ExecutePhase"/> reject a context whose world does not own that registry.
/// </para>
/// <para>
/// Execution performs no reflection, no LINQ, and no allocation: the descriptors and cadences are resolved
/// at build time and stored in arrays.
/// </para>
/// <para>
/// A system whose descriptor sets <see cref="SystemDescriptor.EnforceWrites"/> throws when it writes, adds or
/// removes a component it did not declare. Buffered structural commands and reads are not checked.
/// </para>
/// </remarks>
public sealed class SystemGraph
{
    private static readonly SystemPhase[] PhaseOrder =
    [
        SystemPhase.Ingress,
        SystemPhase.PreSimulation,
        SystemPhase.Simulation,
        SystemPhase.PostSimulation,
        SystemPhase.GlobalDomain,
        SystemPhase.Replication,
        SystemPhase.Persistence,
    ];

    private readonly ComponentRegistry _components;
    private readonly SystemPhasePlan[] _plans;
    private readonly ReadOnlyCollection<SystemDescriptor> _systems;
    private readonly ReadOnlyCollection<SystemHazard> _hazards;
    private readonly ISystemPhaseBoundary? _boundary;

    private SystemGraph(
        ComponentRegistry components,
        SystemPhasePlan[] plans,
        SystemDescriptor[] planOrder,
        SystemHazard[] hazards,
        ISystemPhaseBoundary? boundary
    )
    {
        _components = components;
        _plans = plans;
        _systems = Array.AsReadOnly(planOrder);
        _hazards = Array.AsReadOnly(hazards);
        _boundary = boundary;
    }

    /// <summary>The <see cref="Exception.Data"/> key naming the system that threw.</summary>
    public const string FaultedSystemKey = "CryBits.System";

    /// <summary>Every system in flat plan order: phase order, then each phase's validated plan order.</summary>
    public IReadOnlyList<SystemDescriptor> Systems => _systems;

    /// <summary>
    /// The read-after-write hazards of the plan, in deterministic order, for auditing only.
    /// </summary>
    /// <remarks>
    /// Each entry names a writer and a reader of the same component in the same phase with no ordering path
    /// between them. The graph does not reject those pairs and does not treat their execution order as an
    /// error; the list exists so a host or a debug assertion can confirm the plan order is the intended one.
    /// The order is stable: systems in plan order, each pair in plan order, each component in write order.
    /// </remarks>
    public IReadOnlyList<SystemHazard> ReadWriteHazards => _hazards;

    /// <summary>Validates a set of systems and produces their deterministic execution plan.</summary>
    /// <param name="components">The component registry the declared read and write types are resolved against.</param>
    /// <param name="systems">
    /// The descriptors to schedule, in declaration order. Declaration order is only a final tie-break; it
    /// never overrides the phase order or the ordering constraints.
    /// </param>
    /// <param name="boundary">
    /// The optional scheduler-owned seam invoked between phases. Without one, the graph runs the systems
    /// back to back, which is only valid when no phase-boundary services are attached to the zone.
    /// </param>
    /// <returns>The validated graph, bound to <paramref name="components"/>.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The sequence contains a null descriptor.</exception>
    /// <exception cref="SystemGraphException">
    /// The declarations are invalid: duplicate systems, unknown component types, unknown ordering targets,
    /// cross-phase ordering, a cycle, or ambiguous writers.
    /// </exception>
    public static SystemGraph Build(
        ComponentRegistry components,
        IEnumerable<SystemDescriptor> systems,
        ISystemPhaseBoundary? boundary = null
    )
    {
        ArgumentNullException.ThrowIfNull(components);
        ArgumentNullException.ThrowIfNull(systems);

        var declared = Materialize(systems);
        var byType = ValidateDeclarations(components, declared);

        var plans = new SystemPhasePlan[PhaseOrder.Length];
        var flat = new List<SystemDescriptor>(declared.Count);
        var hazards = new List<SystemHazard>();

        for (var phaseIndex = 0; phaseIndex < PhaseOrder.Length; phaseIndex++)
        {
            var phase = PhaseOrder[phaseIndex];
            var nodes = SelectPhase(declared, phase);
            var indices = Index(nodes);
            var adjacency = BuildAdjacency(nodes, indices, byType, phase);
            AddNamedEdges(nodes, adjacency, declared, phase);

            RejectCycles(nodes, adjacency, phase);
            ValidatePairs(nodes, adjacency, phase, hazards);

            var ordered = TopologicalOrder(nodes, adjacency);
            plans[phaseIndex] = new SystemPhasePlan(ordered, components);

            for (var i = 0; i < ordered.Length; i++)
            {
                flat.Add(ordered[i]);
            }
        }

        return new SystemGraph(components, plans, [.. flat], [.. hazards], boundary);
    }

    /// <summary>Runs every phase of one tick in the fixed phase order.</summary>
    /// <param name="context">The tick context shared by every system of the tick.</param>
    /// <exception cref="InvalidOperationException">
    /// The context belongs to a world that does not own the component registry this graph was validated
    /// against.
    /// </exception>
    /// <remarks>
    /// The configured <see cref="ISystemPhaseBoundary"/>, when present, is called before and after every
    /// phase. A graph built without a boundary runs the systems back to back; that is only valid when no
    /// phase-boundary services are attached to the zone.
    /// </remarks>
    public void Execute(in SystemContext context)
    {
        ValidateContext(in context);

        for (var i = 0; i < _plans.Length; i++)
        {
            var phase = PhaseOrder[i];

            _boundary?.OnPhaseEntering(phase);
            _plans[i].Execute(in context);
            _boundary?.OnPhaseCompleted(phase, in context);
        }
    }

    /// <summary>Runs one phase of one tick.</summary>
    /// <param name="phase">The phase to run.</param>
    /// <param name="context">The tick context shared by every system of the tick.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="phase"/> is not a defined phase.</exception>
    /// <exception cref="InvalidOperationException">
    /// The context belongs to a world that does not own the component registry this graph was validated
    /// against.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Exposed for hosts that interleave phase work of their own, and for tests that pin one phase. Running
    /// a phase out of the fixed order is the caller's responsibility; <see cref="Execute"/> always uses the
    /// fixed order.
    /// </para>
    /// <para>
    /// The configured <see cref="ISystemPhaseBoundary"/>, when present, is called for this phase only,
    /// with the same entering/completed pairing <see cref="Execute"/> uses.
    /// </para>
    /// </remarks>
    public void ExecutePhase(SystemPhase phase, in SystemContext context)
    {
        var index = (int)phase;
        if ((uint)index >= (uint)_plans.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(phase), phase, "The phase is not a defined SystemPhase.");
        }

        ValidateContext(in context);

        _boundary?.OnPhaseEntering(phase);
        _plans[index].Execute(in context);
        _boundary?.OnPhaseCompleted(phase, in context);
    }

    /// <summary>Rejects a context whose world does not own the registry this graph was built against.</summary>
    private void ValidateContext(in SystemContext context)
    {
        if (!ReferenceEquals(context.World.Components, _components))
        {
            throw new InvalidOperationException(
                "The system graph is bound to the component registry it was built against; one graph belongs to one zone/world. Build a separate graph for a different world."
            );
        }
    }

    /// <summary>Copies the descriptor sequence and rejects nulls.</summary>
    private static List<SystemDescriptor> Materialize(IEnumerable<SystemDescriptor> systems)
    {
        var declared = new List<SystemDescriptor>();

        foreach (var descriptor in systems)
        {
            if (descriptor is null)
            {
                throw new ArgumentException("The system sequence must not contain null descriptors.", nameof(systems));
            }

            declared.Add(descriptor);
        }

        return declared;
    }

    /// <summary>Rejects duplicate system types and unknown component types.</summary>
    private static Dictionary<Type, SystemDescriptor> ValidateDeclarations(
        ComponentRegistry components,
        List<SystemDescriptor> declared
    )
    {
        var byType = new Dictionary<Type, SystemDescriptor>(declared.Count);

        for (var i = 0; i < declared.Count; i++)
        {
            var descriptor = declared[i];
            if (!byType.TryAdd(descriptor.SystemType, descriptor))
            {
                throw new SystemGraphException(
                    SystemGraphErrorCode.DuplicateSystem,
                    $"The system type {Describe(descriptor.SystemType)} is declared more than once; a system can run at most once per graph.",
                    [descriptor.SystemType]
                );
            }
        }

        var registered = new HashSet<Type>();
        foreach (var column in components.All)
        {
            registered.Add(column.ComponentType);
        }

        for (var i = 0; i < declared.Count; i++)
        {
            var descriptor = declared[i];
            RejectUnknownComponents(descriptor, descriptor.Reads, registered, "reads");
            RejectUnknownComponents(descriptor, descriptor.Writes, registered, "writes");
        }

        return byType;
    }

    /// <summary>Rejects a declared component type that the registry does not know.</summary>
    private static void RejectUnknownComponents(
        SystemDescriptor descriptor,
        IReadOnlyList<Type> types,
        HashSet<Type> registered,
        string access
    )
    {
        for (var i = 0; i < types.Count; i++)
        {
            var component = types[i];
            if (registered.Contains(component))
            {
                continue;
            }

            throw new SystemGraphException(
                SystemGraphErrorCode.UnknownComponent,
                $"The system {Describe(descriptor.SystemType)} {access} {Describe(component)}, which is not registered in the component registry.",
                [descriptor.SystemType, component]
            );
        }
    }

    /// <summary>Selects the descriptors of one phase, preserving declaration order.</summary>
    private static SystemDescriptor[] SelectPhase(List<SystemDescriptor> declared, SystemPhase phase)
    {
        var count = 0;
        for (var i = 0; i < declared.Count; i++)
        {
            if (declared[i].Phase == phase)
            {
                count++;
            }
        }

        var nodes = new SystemDescriptor[count];
        var slot = 0;
        for (var i = 0; i < declared.Count; i++)
        {
            if (declared[i].Phase == phase)
            {
                nodes[slot++] = declared[i];
            }
        }

        return nodes;
    }

    /// <summary>Maps each system type of a phase to its node index.</summary>
    private static Dictionary<Type, int> Index(SystemDescriptor[] nodes)
    {
        var indices = new Dictionary<Type, int>(nodes.Length);
        for (var i = 0; i < nodes.Length; i++)
        {
            indices.Add(nodes[i].SystemType, i);
        }

        return indices;
    }

    /// <summary>Builds the constraint edges of one phase and validates every ordering reference.</summary>
    private static bool[] BuildAdjacency(
        SystemDescriptor[] nodes,
        Dictionary<Type, int> indices,
        Dictionary<Type, SystemDescriptor> byType,
        SystemPhase phase
    )
    {
        var n = nodes.Length;
        var adjacency = new bool[n * n];

        for (var i = 0; i < n; i++)
        {
            var node = nodes[i];
            AddEdges(node.After, mustRunBeforeNode: true);
            AddEdges(node.Before, mustRunBeforeNode: false);

            void AddEdges(IReadOnlyList<Type> referenced, bool mustRunBeforeNode)
            {
                for (var r = 0; r < referenced.Count; r++)
                {
                    var target = referenced[r];

                    if (target == node.SystemType)
                    {
                        throw new SystemGraphCycleException(
                            $"The system {Describe(node.SystemType)} orders itself against itself in phase {phase}.",
                            [node.SystemType]
                        );
                    }

                    if (!byType.TryGetValue(target, out var other))
                    {
                        throw new SystemGraphException(
                            SystemGraphErrorCode.UnknownOrderingTarget,
                            $"The system {Describe(node.SystemType)} orders itself against {Describe(target)}, which is not part of the graph.",
                            [node.SystemType, target]
                        );
                    }

                    if (other.Phase != phase)
                    {
                        throw new SystemGraphException(
                            SystemGraphErrorCode.CrossPhaseOrdering,
                            $"The system {Describe(node.SystemType)} of phase {phase} orders itself against {Describe(target)} of phase {other.Phase}; an ordering constraint cannot cross a phase.",
                            [node.SystemType, target]
                        );
                    }

                    var targetIndex = indices[target];
                    if (mustRunBeforeNode)
                    {
                        adjacency[(targetIndex * n) + i] = true;
                    }
                    else
                    {
                        adjacency[(i * n) + targetIndex] = true;
                    }
                }
            }
        }

        return adjacency;
    }

    /// <summary>Adds the edges of the ordering constraints that name a system or a stage.</summary>
    private static void AddNamedEdges(
        SystemDescriptor[] nodes,
        bool[] adjacency,
        List<SystemDescriptor> declared,
        SystemPhase phase
    )
    {
        var n = nodes.Length;
        for (var i = 0; i < n; i++)
        {
            Add(nodes[i].RunsAfter, mustRunBeforeNode: true);
            Add(nodes[i].RunsBefore, mustRunBeforeNode: false);

            void Add(IReadOnlyList<string> names, bool mustRunBeforeNode)
            {
                foreach (var name in names)
                {
                    var found = false;
                    for (var j = 0; j < n; j++)
                    {
                        if (j != i && Matches(nodes[j], name))
                        {
                            adjacency[mustRunBeforeNode ? (j * n) + i : (i * n) + j] = true;
                            found = true;
                        }
                    }

                    if (found || Matches(nodes[i], name))
                    {
                        continue;
                    }

                    var type = nodes[i].SystemType;
                    if (declared.Exists(other => Matches(other, name)))
                    {
                        throw new SystemGraphException(
                            SystemGraphErrorCode.CrossPhaseOrdering,
                            $"The system {Describe(type)} of phase {phase} orders itself against '{name}', which runs in another phase; an ordering constraint cannot cross a phase.",
                            [type]
                        );
                    }

                    var known = declared
                        .SelectMany(other => new[] { other.Name, other.Stage })
                        .OfType<string>()
                        .Distinct()
                        .Order(StringComparer.Ordinal);
                    throw new SystemGraphException(
                        SystemGraphErrorCode.UnknownOrderingTarget,
                        $"The system {Describe(type)} orders itself against '{name}', which no system or stage is called. Known names: {string.Join(", ", known)}.",
                        [type]
                    );
                }
            }
        }

        static bool Matches(SystemDescriptor system, string name) =>
            string.Equals(system.Name, name, StringComparison.Ordinal)
            || string.Equals(system.Stage, name, StringComparison.Ordinal);
    }

    /// <summary>Rejects a cycle in the ordering constraints of one phase.</summary>
    /// <remarks>
    /// The walk is an iterative depth-first search in declaration order, so the reported cycle is
    /// deterministic for a given set of declarations.
    /// </remarks>
    private static void RejectCycles(SystemDescriptor[] nodes, bool[] adjacency, SystemPhase phase)
    {
        var n = nodes.Length;
        var state = new byte[n];
        var path = new int[n];
        var cursor = new int[n];

        for (var start = 0; start < n; start++)
        {
            if (state[start] != 0)
            {
                continue;
            }

            var depth = 0;
            path[0] = start;
            cursor[0] = 0;
            state[start] = 1;

            while (depth >= 0)
            {
                var node = path[depth];
                var next = -1;

                for (var candidate = cursor[depth]; candidate < n; candidate++)
                {
                    if (!adjacency[(node * n) + candidate])
                    {
                        continue;
                    }

                    cursor[depth] = candidate + 1;
                    next = candidate;
                    break;
                }

                if (next < 0)
                {
                    state[node] = 2;
                    depth--;
                    continue;
                }

                if (state[next] == 1)
                {
                    var begin = 0;
                    while (path[begin] != next)
                    {
                        begin++;
                    }

                    var cycle = new Type[depth - begin + 1];
                    for (var i = begin; i <= depth; i++)
                    {
                        cycle[i - begin] = nodes[path[i]].SystemType;
                    }

                    throw new SystemGraphCycleException(BuildCycleMessage(phase, cycle), cycle);
                }

                if (state[next] == 2)
                {
                    continue;
                }

                depth++;
                path[depth] = next;
                cursor[depth] = 0;
                state[next] = 1;
            }
        }
    }

    /// <summary>Builds the cycle message, spelling out the closing edge.</summary>
    private static string BuildCycleMessage(SystemPhase phase, Type[] cycle)
    {
        var text = new StringBuilder();

        for (var i = 0; i <= cycle.Length; i++)
        {
            if (i > 0)
            {
                text.Append(" -> ");
            }

            text.Append(cycle[i % cycle.Length].Name);
        }

        return $"The ordering constraints of phase {phase} contain a cycle: {text}.";
    }

    /// <summary>
    /// Rejects two unordered writers of the same component and records the unordered read-after-write
    /// pairs of the phase.
    /// </summary>
    /// <remarks>
    /// The pair walk runs in plan-adjacent declaration order with <c>i</c> before <c>j</c>, so the recorded
    /// hazards are deterministic for a given set of declarations. A write/write pair is still rejected
    /// before any hazard is recorded for it, because the plan cannot exist.
    /// </remarks>
    private static void ValidatePairs(
        SystemDescriptor[] nodes,
        bool[] adjacency,
        SystemPhase phase,
        List<SystemHazard> hazards
    )
    {
        var n = nodes.Length;
        var reachable = Reachability(n, adjacency);

        for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                if (reachable[(i * n) + j] || reachable[(j * n) + i])
                {
                    continue;
                }

                var shared = SharedWrite(nodes[i], nodes[j]);
                if (shared is not null)
                {
                    throw new SystemGraphException(
                        SystemGraphErrorCode.AmbiguousWriter,
                        $"The systems {Describe(nodes[i].SystemType)} and {Describe(nodes[j].SystemType)} both write {Describe(shared)} in phase {phase} without an ordering path between them.",
                        [nodes[i].SystemType, nodes[j].SystemType, shared]
                    );
                }

                var forward = FirstWriteRead(nodes[i], nodes[j]);
                if (forward is not null)
                {
                    hazards.Add(new SystemHazard(nodes[i].SystemType, nodes[j].SystemType, forward));
                }

                var backward = FirstWriteRead(nodes[j], nodes[i]);
                if (backward is not null)
                {
                    hazards.Add(new SystemHazard(nodes[j].SystemType, nodes[i].SystemType, backward));
                }
            }
        }
    }

    /// <summary>Finds a component the writer writes and the reader reads, in the writer's write order.</summary>
    private static Type? FirstWriteRead(SystemDescriptor writer, SystemDescriptor reader)
    {
        for (var i = 0; i < writer.Writes.Count; i++)
        {
            var type = writer.Writes[i];
            if (reader.Reads.Contains(type))
            {
                return type;
            }
        }

        return null;
    }

    /// <summary>Computes the transitive closure of the constraint edges.</summary>
    private static bool[] Reachability(int n, bool[] adjacency)
    {
        var reachable = (bool[])adjacency.Clone();

        for (var k = 0; k < n; k++)
        {
            for (var i = 0; i < n; i++)
            {
                if (!reachable[(i * n) + k])
                {
                    continue;
                }

                for (var j = 0; j < n; j++)
                {
                    if (reachable[(k * n) + j])
                    {
                        reachable[(i * n) + j] = true;
                    }
                }
            }
        }

        return reachable;
    }

    /// <summary>Finds a component type both systems write, in the first system's write order.</summary>
    private static Type? SharedWrite(SystemDescriptor left, SystemDescriptor right)
    {
        for (var i = 0; i < left.Writes.Count; i++)
        {
            var type = left.Writes[i];
            for (var j = 0; j < right.Writes.Count; j++)
            {
                if (right.Writes[j] == type)
                {
                    return type;
                }
            }
        }

        return null;
    }

    /// <summary>Produces the topological order of one phase with a deterministic tie-break.</summary>
    private static SystemDescriptor[] TopologicalOrder(SystemDescriptor[] nodes, bool[] adjacency)
    {
        var n = nodes.Length;
        var inDegree = new int[n];

        for (var from = 0; from < n; from++)
        {
            for (var to = 0; to < n; to++)
            {
                if (adjacency[(from * n) + to])
                {
                    inDegree[to]++;
                }
            }
        }

        var ordered = new SystemDescriptor[n];
        var placed = new bool[n];

        for (var slot = 0; slot < n; slot++)
        {
            var pick = -1;

            for (var candidate = 0; candidate < n; candidate++)
            {
                if (placed[candidate] || inDegree[candidate] != 0)
                {
                    continue;
                }

                if (pick < 0 || Precedes(nodes[candidate], candidate, nodes[pick], pick))
                {
                    pick = candidate;
                }
            }

            if (pick < 0)
            {
                throw new InvalidOperationException(
                    "The phase plan is not resolvable; cycle detection should have rejected this graph."
                );
            }

            placed[pick] = true;
            ordered[slot] = nodes[pick];

            for (var to = 0; to < n; to++)
            {
                if (adjacency[(pick * n) + to])
                {
                    inDegree[to]--;
                }
            }
        }

        return ordered;
    }

    /// <summary>Orders two ready systems: type name ordinal, then declaration order.</summary>
    private static bool Precedes(SystemDescriptor left, int leftIndex, SystemDescriptor right, int rightIndex)
    {
        var comparison = string.CompareOrdinal(left.SystemType.Name, right.SystemType.Name);
        if (comparison != 0)
        {
            return comparison < 0;
        }

        comparison = string.CompareOrdinal(left.SystemType.FullName, right.SystemType.FullName);
        if (comparison != 0)
        {
            return comparison < 0;
        }

        return leftIndex < rightIndex;
    }

    /// <summary>Gets the diagnostic name of a type.</summary>
    private static string Describe(Type type) => type.FullName ?? type.Name;
}
