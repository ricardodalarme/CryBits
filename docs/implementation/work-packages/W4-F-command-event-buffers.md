# W4-F — Typed Command, Event, and Structural Buffers

**Branch:** `feat/w4-f-command-event-buffers` · **Worktree:** `.slim/worktrees/w4-f-command-event-buffers`

## Scope

- `src/CryBits.Simulation/Buffers/**`
- `tests/CryBits.Simulation.Tests/Buffers/**`

W4-C must be merged first. Do not edit the solution, props, packages, docs, or
other projects.

## Why typed buffers

Commands are requests and events are facts. Neither may be represented as
`Action<World>` closures or a single untyped payload union: closures allocate,
hide ordering, and make replay/state hashing impossible. Buffers are typed,
deterministic, and scheduler-owned.

## CommandBuffer

```csharp
public sealed class CommandBuffer
{
    public int Count { get; }
    public IReadOnlyList<Type> RegisteredTypes { get; }

    public void Add<T>(in T command) where T : struct;
    public ReadOnlySpan<T> Get<T>() where T : struct;
    public void Clear();
}
```

Rules:

- Per-type insertion order is preserved exactly.
- `Add<T>` stores into a typed `List<T>`; the erasure dictionary is only for
  type lookup, never for iteration.
- `Get<T>` returns a span over the typed list; it is valid until the next
  `Add<T>`/`Clear`.
- No boxing per command. No LINQ. No reflection at execution time.
- Unknown type -> empty span.
- Cross-type ordering is the scheduler's responsibility: ingress sorts client
  commands by `(SessionId, Sequence)` before adding, and systems run in plan
  order, so their emitted commands are appended deterministically.
- `Clear` removes all typed lists.

## EventBuffer

```csharp
public sealed class EventBuffer
{
    public int Phase { get; }

    public void Emit<T>(in T evt) where T : struct;
    public ReadOnlySpan<T> Read<T>() where T : struct;

    public void BeginPhase();
    public void EndPhase();
    public void Clear();
}
```

Rules:

- Exactly two generations: current (readable) and next (write target).
- Events emitted in phase N are readable in phase N+1 after `EndPhase()` swaps
  and clears the old generation.
- Same-phase visibility is not implicit. A system that needs same-phase events
  must declare it; that mechanism is W4-G/W4-J, not this package.
- Event order per type is emission order. Cross-type ordering is phase-defined.
- No event is dropped by the swap; the old generation is cleared only after the
  new phase begins.
- `BeginPhase` increments `Phase` and prepares the next generation.
- No boxing per event.

## StructuralCommandBuffer

Structural changes are commands, applied at phase boundaries:

```csharp
public readonly record struct SpawnEntityCommand(EntityKey Key);
public readonly record struct DestroyEntityCommand(EntityHandle Handle);
public readonly record struct AddComponentCommand<T>(EntityHandle Handle, T Value) where T : struct;
public readonly record struct RemoveComponentCommand(EntityHandle Handle, ushort ComponentId);

public sealed class StructuralCommandBuffer
{
    public int Count { get; }
    public void Spawn(in SpawnEntityCommand command);
    public void Destroy(in DestroyEntityCommand command);
    public void AddComponent<T>(in AddComponentCommand<T> command) where T : struct;
    public void RemoveComponent(in RemoveComponentCommand command);
    public void Clear();
}
```

Rules:

- Insertion order is preserved across all structural command kinds.
- The scheduler applies them at the declared boundary (typically start of tick
  or end of phase), never in the middle of a system.
- Applying a structural command may fail (dead handle, duplicate component).
  Failures are recorded as `StructuralCommandRejected` diagnostics/events; they
  never abort the tick.
- Components added through this buffer go through the world write API, so
  signatures, revisions, and change tracking stay correct.
- The buffer does not hold closures or delegates.

## Tests

- Command per-type order and isolation; `Get<T>` unknown type empty; clear.
- Event phase visibility: emit in phase 0, read after `EndPhase` in phase 1;
  old generation cleared; per-type order preserved.
- Structural command order across spawn/destroy/add/remove; apply through a
  real `World` and verify signature/revision/change set; rejection of dead
  handles and duplicate components.
- Determinism: same command/event sequence produces identical buffer contents
  regardless of dictionary/hash iteration.
- No LINQ/reflection in the hot path (code inspection; no test can prove this).
- `Clear` resets counts and spans.

## Acceptance

```bash
dotnet build src/CryBits.Simulation/CryBits.Simulation.csproj -c Debug --nologo
dotnet test tests/CryBits.Simulation.Tests/CryBits.Simulation.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(sim): add typed command and event buffers`
2. `feat(sim): add structural command buffer`

Each body references `Refs: W4-F`.

## Scheduler integration (W4-E boundary hook)

W4-E now exposes an optional `ISystemPhaseBoundary` seam on `SystemGraph`
(`OnPhaseEntering(SystemPhase)` / `OnPhaseCompleted(SystemPhase, in SystemContext)`),
invoked once per executed phase by both `Execute` and `ExecutePhase`.

The buffers must plug in there, not in each system:

- `OnPhaseEntering`: `EventBuffer.BeginPhase()`; then apply any structural
  commands released at the phase start.
- `OnPhaseCompleted`: apply structural commands emitted during the phase, then
  `EventBuffer.EndPhase()` so events become visible in the next phase.
- A `BuffersPhaseBoundary` adapter (or equivalent) implements the seam and owns
  both buffers plus the structural buffer.
- `Execute` without a boundary is only valid when no buffers are attached; a
  host that runs systems directly must not skip phase boundaries.
- The boundary must be allocation-free per tick and must not mutate the world
  except through structural command application.
- Tests: a fake boundary records the enter/complete pairs; a two-phase scenario
  proves an event emitted in phase N is readable in phase N+1 and not in N; a
  structural spawn/destroy emitted in a phase is applied at the boundary and is
  visible to the next phase's queries.

`SystemContext` currently carries no buffer references; W4-F extends it
additively (the type is a `readonly ref struct`). Do not change the W4-E graph
API beyond what the seam requires.

## Entry conditions from the W4-E re-review

- The phase boundary is currently **success-path only**: `OnPhaseCompleted` is
  skipped when a system throws. The buffer adapter must expose a `Reset()` (or
  `AbortPhase()`) that the host calls on the `ZoneState.AbortTick` path so an
  unswapped event generation and undrained structural commands cannot leak into
  the next tick. Add a throwing-system test that asserts the reset contract.
- `SystemHazard` entries are unordered read/write pairs in declaration order and
  only the first shared component per direction. Either consume them as
  advisory or extend the hazard record; do not assume topological ordering.
- `SystemContext` validates presence but not agreement. When W4-F extends the
  context, also reject `tick.WorldSeed != random.WorldSeed` and
  `tick.ContentRevision != content.Revision` (the W4-E test kit pairs
  `ContentSnapshot.Empty` with a non-empty revision and must be updated).
- The scheduler's boundary seam takes `SystemPhase` on entry and
  `(SystemPhase, in SystemContext)` on completion; `OnPhaseEntering` has no
  context, so the adapter must capture the world reference at construction.

## Follow-ups from the W4-F review

- Structural rejection facts must survive the whole tick: accumulate until an
  explicit `Clear()`/boundary tick end. Per-`Apply` clearing loses the ingress
  batch before the host can observe it.
- `BuffersPhaseBoundary.Reset()` must define and pin what happens to `Commands`
  (clear them, or document the host-owned retention).
- Structural spawns that add `Position` must be reconciled with
  `ZoneSpatialIndex` by the host or W4-G; `Validate` otherwise fails. Document
  the obligation on `Apply`/the boundary.
- Duplicate spawn keys are not detected by the world. Either reject in-batch
  duplicates in the buffer or make ingress dedupe an explicit W4-G obligation.
- Component removal resolves ids through `ComponentSchemaCatalog`; a new
  component must be added to the remover table. Guard it with a catalog-driven
  test so drift fails fast instead of surfacing as `UnsupportedComponent`.
- The boundary must also verify the context's buffers belong to it, not just
  the world.
