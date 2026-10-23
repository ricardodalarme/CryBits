using CryBits.Simulation.Ecs;
using System.Collections.ObjectModel;
using System.Text;

namespace CryBits.Simulation.Scheduling;

/// <summary>
/// The validated execution plan of a set of systems.
/// </summary>
/// <remarks>
/// <para>
/// A graph is built once, at startup, and then executed once per tick. <see cref="Build"/> rejects every
/// declaration that could produce a non-deterministic order: duplicate systems, unknown component types,
/// ordering constraints that cross a phase, cycles, and two writers of the same component without an
/// ordering path between them.
/// </para>
/// <para>
/// Phases always execute in the fixed order <see cref="SystemPhase.Ingress"/>,
/// <see cref="SystemPhase.PreSimulation"/>, <see cref="SystemPhase.Simulation"/>,
/// <see cref="SystemPhase.PostSimulation"/>, <see cref="SystemPhase.GlobalDomain"/>,
/// <see cref="SystemPhase.Replication"/>, and <see cref="SystemPhase.Persistence"/>. Within a phase the
/// plan runs in topological order, ties broken by system type name ordinal and then by declaration order.
/// The result is independent of the order descriptors were registered in.
/// </para>
/// <para>
/// Execution performs no reflection, no LINQ, and no allocation: the descriptors and cadences are resolved
/// at build time and stored in arrays.
/// </para>
/// <para>
/// TODO(W4-F): debug builds do not yet assert that a system only writes its declared components. The
/// change set records masks per entity, not per system, so attribution needs the scheduler-owned flush
/// points that W4-F introduces. Until then the graph enforces the contract declaratively and the assertion
/// is deferred; add it here once systems run against a per-system write window.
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

    private readonly SystemPhasePlan[] _plans;
    private readonly ReadOnlyCollection<SystemDescriptor> _systems;

    private SystemGraph(SystemPhasePlan[] plans, SystemDescriptor[] planOrder)
    {
        _plans = plans;
        _systems = Array.AsReadOnly(planOrder);
    }

    /// <summary>Every system in flat plan order: phase order, then each phase's validated plan order.</summary>
    public IReadOnlyList<SystemDescriptor> Systems => _systems;

    /// <summary>Validates a set of systems and produces their deterministic execution plan.</summary>
    /// <param name="components">The component registry the declared read and write types are resolved against.</param>
    /// <param name="systems">
    /// The descriptors to schedule, in declaration order. Declaration order is only a final tie-break; it
    /// never overrides the phase order or the ordering constraints.
    /// </param>
    /// <returns>The validated graph.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The sequence contains a null descriptor.</exception>
    /// <exception cref="SystemGraphException">
    /// The declarations are invalid: duplicate systems, unknown component types, unknown ordering targets,
    /// cross-phase ordering, a cycle, or ambiguous writers.
    /// </exception>
    public static SystemGraph Build(ComponentRegistry components, IEnumerable<SystemDescriptor> systems)
    {
        ArgumentNullException.ThrowIfNull(components);
        ArgumentNullException.ThrowIfNull(systems);

        var declared = Materialize(systems);
        var byType = ValidateDeclarations(components, declared);

        var plans = new SystemPhasePlan[PhaseOrder.Length];
        var flat = new List<SystemDescriptor>(declared.Count);

        for (var phaseIndex = 0; phaseIndex < PhaseOrder.Length; phaseIndex++)
        {
            var phase = PhaseOrder[phaseIndex];
            var nodes = SelectPhase(declared, phase);
            var indices = Index(nodes);
            var adjacency = BuildAdjacency(nodes, indices, byType, phase);

            RejectCycles(nodes, adjacency, phase);
            RejectAmbiguousWriters(nodes, adjacency, phase);

            var ordered = TopologicalOrder(nodes, adjacency);
            plans[phaseIndex] = new SystemPhasePlan(ordered);

            for (var i = 0; i < ordered.Length; i++)
            {
                flat.Add(ordered[i]);
            }
        }

        return new SystemGraph(plans, [.. flat]);
    }

    /// <summary>Runs every phase of one tick in the fixed phase order.</summary>
    /// <param name="context">The tick context shared by every system of the tick.</param>
    public void Execute(in SystemContext context)
    {
        for (var i = 0; i < _plans.Length; i++)
        {
            _plans[i].Execute(in context);
        }
    }

    /// <summary>Runs one phase of one tick.</summary>
    /// <param name="phase">The phase to run.</param>
    /// <param name="context">The tick context shared by every system of the tick.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="phase"/> is not a defined phase.</exception>
    /// <remarks>
    /// Exposed for hosts that interleave phase work of their own, and for tests that pin one phase. Running
    /// a phase out of the fixed order is the caller's responsibility; <see cref="Execute"/> always uses the
    /// fixed order.
    /// </remarks>
    public void ExecutePhase(SystemPhase phase, in SystemContext context)
    {
        var index = (int)phase;
        if ((uint)index >= (uint)_plans.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(phase), phase, "The phase is not a defined SystemPhase.");
        }

        _plans[index].Execute(in context);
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
        List<SystemDescriptor> declared)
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
                    [descriptor.SystemType]);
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
        string access)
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
                [descriptor.SystemType, component]);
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
        SystemPhase phase)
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
                            [node.SystemType]);
                    }

                    if (!byType.TryGetValue(target, out var other))
                    {
                        throw new SystemGraphException(
                            SystemGraphErrorCode.UnknownOrderingTarget,
                            $"The system {Describe(node.SystemType)} orders itself against {Describe(target)}, which is not part of the graph.",
                            [node.SystemType, target]);
                    }

                    if (other.Phase != phase)
                    {
                        throw new SystemGraphException(
                            SystemGraphErrorCode.CrossPhaseOrdering,
                            $"The system {Describe(node.SystemType)} of phase {phase} orders itself against {Describe(target)} of phase {other.Phase}; an ordering constraint cannot cross a phase.",
                            [node.SystemType, target]);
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

        return $"The ordering constraints of phase {phase} contain a cycle: {text.ToString()}.";
    }

    /// <summary>Rejects two systems that write the same component without an ordering path between them.</summary>
    private static void RejectAmbiguousWriters(SystemDescriptor[] nodes, bool[] adjacency, SystemPhase phase)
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
                if (shared is null)
                {
                    continue;
                }

                throw new SystemGraphException(
                    SystemGraphErrorCode.AmbiguousWriter,
                    $"The systems {Describe(nodes[i].SystemType)} and {Describe(nodes[j].SystemType)} both write {Describe(shared)} in phase {phase} without an ordering path between them.",
                    [nodes[i].SystemType, nodes[j].SystemType, shared]);
            }
        }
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
                    "The phase plan is not resolvable; cycle detection should have rejected this graph.");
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
    private static bool Precedes(
        SystemDescriptor left,
        int leftIndex,
        SystemDescriptor right,
        int rightIndex)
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
