# W4-A/B/C — ECS Core: Entities, Columns, Queries, Change Tracking

**Branch:** `feat/w4-a-ecs-core` · **Worktree:** `.slim/worktrees/w4-a-ecs-core`

## Scope

Create the ECS foundation inside `CryBits.Simulation` (references `Core`,
`Content`, `Simulation.Contracts`, `Simulation.Movement`):

- `src/CryBits.Simulation/Ecs/**`
- `tests/CryBits.Simulation.Tests/Ecs/**`

Do not edit the solution, props, packages, docs, or other projects. The
orchestrator creates the project skeleton and solution entry.

## Entity table

`EntityFlags` `[Flags]`: `None = 0`, `Alive = 1`, `PendingDestroy = 2`.

`EntityTable`:

- `int Capacity`, `int AliveCount`
- `EntityHandle Create(EntityKey key)`
- `bool Destroy(EntityHandle handle)`
- `bool IsAlive(EntityHandle handle)`
- `EntityKey Key(EntityHandle handle)`
- `BitSet256 Signature(EntityHandle handle)`
- `void AddToSignature(EntityHandle handle, ushort componentId)`
- `void RemoveFromSignature(EntityHandle handle, ushort componentId)`
- `EntityEnumerator Alive()` — ascending slot index.

Rules:

- Slot 0 is valid. `EntityHandle.None.Index == uint.MaxValue`.
- Generation starts at 1 and increments on reuse. A stale handle never resolves
  to a new entity.
- If a generation would overflow, retire the slot instead of wrapping.
- Destroy clears `Alive`, records the key for the despawn change, and pushes the
  slot to the free list. Component removal is the world's responsibility.
- No public mutable arrays.

## Component columns

```csharp
public interface IComponentColumn
{
    ushort Id { get; }
    Type ComponentType { get; }
    int Count { get; }
    bool Has(EntityHandle handle);
    bool Remove(EntityHandle handle);
    ulong Revision(EntityHandle handle);
    void Clear();
}

public sealed class ComponentColumn<T> : IComponentColumn where T : unmanaged
```

`ComponentColumn<T>` uses sparse-set storage:

- `int[] sparse` (entity index -> dense index, -1 absent)
- `EntityHandle[] owners`
- `T[] values`
- `ulong[] revisions`
- `int count`

Operations:

- `internal void Add(EntityHandle handle, in T value)` (throws if present)
- `internal bool Remove(EntityHandle handle)` (swap-back, repair sparse)
- `bool Has(EntityHandle handle)`
- `ref readonly T Read(EntityHandle handle)`
- `internal ref T GetRef(EntityHandle handle)`
- `internal void SetRevision(EntityHandle handle, ulong revision)`
- `ReadOnlySpan<T> Values`, `ReadOnlySpan<EntityHandle> Owners` for diagnostics
  and state hashing.
- `internal ulong StructuralVersion`; bumped on add/remove/clear/growth so an
  open write scope can detect structural drift.
- Public `IComponentColumn` is read-only; mutation is the internal
  `IComponentColumnMutator` surface used by `World`/`ComponentRegistry`.

Arrays grow by doubling. No managed references in `T`. No LINQ in hot paths.

## Component registry

`ComponentRegistry`:

- `ComponentColumn<T> Register<T>(ushort id) where T : unmanaged`
- `ComponentColumn<T> Get<T>()`, `IComponentColumn Get(ushort id)`
- `bool TryGet<T>(out ComponentColumn<T> column)`
- `IReadOnlyCollection<IComponentColumn> All`
- `Clear()`

Rules:

- Reject duplicate component IDs and duplicate component types.
- Reject ID 0 and IDs >= 256 until the dirty mask is widened.
- Registration is explicit; no reflection scanning.

## Change tracking

`StructuralChangeKind`: `Spawned`, `Despawned`, `ComponentAdded`,
`ComponentRemoved`.

`StructuralChange(StructuralChangeKind Kind, EntityHandle Entity, EntityKey Key,
ushort ComponentId)`.

`ChangeSet`:

- `int DirtyCount`, `ReadOnlySpan<int> DirtyIndices`
- `BitSet256 ComponentMask(int entityIndex)`
- `void Mark(int entityIndex, ushort componentId)`
- `void MarkStructural(in StructuralChange change)`
- `ReadOnlySpan<StructuralChange> StructuralChanges`
- `void Clear()`
- `void EnsureCapacity(int entityCapacity)`

Exactly one change notion: every write marks the entity/component dirty and
stores the world's new global revision. There is no separate "dirty" vs
"changed" path. A no-op write still bumps the revision; systems avoid no-op
writes and encoders coalesce.

## World

```csharp
public sealed class World
{
    public EntityTable Entities { get; }
    public ComponentRegistry Components { get; }
    public ChangeSet Changes { get; }
    public ulong Revision { get; }
    public Tick Tick { get; }

    public EntityHandle Create(EntityKey key); // deterministic simulation spawn
    public EntityHandle CreateExternal();      // ingress-only; EntityKey.New()
    public bool Destroy(EntityHandle handle);

    public bool Add<T>(EntityHandle handle, in T value) where T : unmanaged;
    public bool Remove<T>(EntityHandle handle) where T : unmanaged;
    public bool Has<T>(EntityHandle handle) where T : unmanaged;
    public ref readonly T Read<T>(EntityHandle handle) where T : unmanaged;
    public WriteScope<T> Write<T>(EntityHandle handle) where T : unmanaged;

    public QueryEnumerable<T1> Query<T1>() where T1 : unmanaged;
    public QueryEnumerable<T1, T2> Query<T1, T2>() where T1 : unmanaged where T2 : unmanaged;
    public QueryEnumerable<T1, T2, T3> Query<T1, T2, T3>() where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged;
}
```

`WriteScope<T>` is a `ref struct`:

```csharp
public ref struct WriteScope<T> where T : unmanaged
{
    public ref T Value { get; }
    public void Dispose(); // bump revision, mark dirty, update signature on add
}
```

- `Write<T>` requires the component to exist.
- `Add<T>` updates the signature; `Remove<T>` clears it.
- `Destroy` removes every registered component, calls `ChangeSet.Forget` for the
  slot, records despawn, and invalidates the handle.
- `Create(EntityKey)` requires a non-empty deterministic key and marks spawn;
  `CreateExternal()` is the only path that calls `EntityKey.New()`.
- `Has<T>` throws `KeyNotFoundException` for an unregistered component, matching
  `Add`/`Read`/`Write`/`Query`.
- `EntityTable.TryGetHandle(int, out EntityHandle)` resolves `DirtyIndices` to
  live handles; `internal AdvanceTick(Tick)` is the zone's clock advance.
- No public method returns a mutable component reference without a scope. A
  structural mutation inside an open scope is rejected before any revision or
  dirty mutation; the write value may already have been assigned and the
  exception is fatal to the tick.

## Queries

- Iterate `EntityTable` slot indices ascending.
- Skip dead entities and entities missing any queried component.
- Return `EntityHandle` values.
- No allocation per query. `foreach` over a struct enumerator.
- Query order is independent of insertion/removal history.

## Tests

- Create/destroy/reuse; generation increments; stale handles fail `IsAlive`.
- Retired slot on generation overflow (simulate by constructing a table state if
  needed).
- Add/remove updates signature and column presence.
- Write bumps global and per-component revision and marks the exact component
  mask; reads do not.
- Query order is ascending and stable after removals.
- Destroy removes all components and records a despawn.
- Component registry rejects duplicate IDs/types and ID 0.
- ChangeSet clear, masks, structural records.
- No public mutable column or signature accessor.
- `where T : unmanaged` compile-time check for a representative component.

## Acceptance

```bash
dotnet build src/CryBits.Simulation/CryBits.Simulation.csproj -c Debug --nologo
dotnet test tests/CryBits.Simulation.Tests/CryBits.Simulation.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(sim): add generational entity table`
2. `feat(sim): add sparse-set component columns`
3. `feat(sim): add world queries and change tracking`

Each body references `Refs: W4-A`, `W4-B`, `W4-C`.
