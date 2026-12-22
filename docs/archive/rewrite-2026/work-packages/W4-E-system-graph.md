# W4-E — Declarative System Graph and Scheduler

**Branch:** `feat/w4-e-system-graph` · **Worktree:** `.slim/worktrees/w4-e-system-graph`

## Scope

- `src/CryBits.Simulation/Scheduling/**`
- `tests/CryBits.Simulation.Tests/Scheduling/**`

W4-D must be merged first. Do not edit the solution, props, packages, docs, or
other projects.

## Concepts

`SystemPhase`: `Ingress`, `PreSimulation`, `Simulation`, `PostSimulation`,
`GlobalDomain`, `Replication`, `Persistence`.

`TickCadence`: `EveryTick` or `EveryN(int n)` with `n >= 1`. This is the
per-system scheduler cadence; it is **not** `TickRate` (ADR-016).

```csharp
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class SystemAttribute : Attribute
{
    public SystemPhase Phase { get; init; } = SystemPhase.Simulation;
    public Type[] Reads { get; init; } = [];
    public Type[] Writes { get; init; } = [];
    public Type[] After { get; init; } = [];
    public Type[] Before { get; init; } = [];
    public int Cadence { get; init; } = 1;
}

public interface ISystem
{
    void Execute(in SystemContext context);
}

public readonly ref struct SystemContext
{
    public World World { get; }
    public ContentSnapshot Content { get; }
    public TickContext Tick { get; }
    public ZoneSpatialIndex Spatial { get; }
    public ReplicationJournal Journal { get; }
}
```

`SystemContext` is a `ref struct` so systems cannot store it. W4-F will add
command/event buffers; keep the shape additive.

## System graph

```csharp
public sealed class SystemGraph
{
    public static SystemGraph Build(
        ComponentRegistry components,
        IEnumerable<SystemDescriptor> systems);

    public IReadOnlyList<SystemDescriptor> Systems { get; }
    public void Execute(in SystemContext context);
    public void ExecutePhase(SystemPhase phase, in SystemContext context);
}
```

`SystemDescriptor` is built from the attribute and the system instance/type:
`Type SystemType`, `ISystem Instance`, `SystemPhase Phase`, `Type[] Reads`,
`Type[] Writes`, `Type[] After`, `Type[] Before`, `int Cadence`.

Build rules:

1. Reject duplicate system types.
2. Reject unknown read/write component types (not registered).
3. Reject a system that writes a type it also reads? Allowed, but record it.
4. Build a DAG per phase from `After`/`Before`.
5. Reject cycles with the participating types.
6. Reject two systems writing the same component in the same phase without an
   explicit ordering path between them.
7. Produce a flat, deterministic plan: topological order; ties broken by system
   type name ordinal, then declaration order.
8. Reject a system declared in a phase whose ordering references a system in a
   different phase.

Execution:

- Phases run in the fixed order above.
- Within a phase, systems run in plan order.
- Cadence: `EveryN(n)` runs when `(tick.Value % n) == 0`; `EveryTick` always.
- A system receives the same `SystemContext`; it must only mutate through the
  world write API.
- Debug builds assert that no system writes a component outside its declared
  write set. This requires the world change set to be inspectable; W4-B provides
  the component masks. If the assertion cannot be implemented cheaply, leave a
  documented TODO and a test for the graph rules.
- No reflection at execution time; descriptors are built once at startup.

## Tests

- Topological order for a simple chain.
- Tie-break is deterministic and independent of registration order.
- Cycle detection with the participating types.
- Ambiguous writer rejection (two writers, no edge).
- Read/write unknown component rejection.
- Cross-phase ordering rejection.
- Cadence: EveryTick, EveryN(2), EveryN(3), tick 0 behavior.
- Phase order is fixed.
- A system cannot see events from the same phase unless explicitly modeled
  later; W4-F owns event visibility. The graph must not silently reorder across
  phases.

## Acceptance

```bash
dotnet build src/CryBits.Simulation/CryBits.Simulation.csproj -c Debug --nologo
dotnet test tests/CryBits.Simulation.Tests/CryBits.Simulation.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(sim): add system descriptors and graph validation`
2. `feat(sim): add deterministic phase scheduler`

Each body references `Refs: W4-E`.
