# W4-D — Zone State, Spatial Index, Replication Journal

**Branch:** `feat/w4-d-zone-spatial-journal` · **Worktree:** `.slim/worktrees/w4-d-zone-spatial-journal`

## Scope

- `src/CryBits.Simulation/Zones/**`
- `src/CryBits.Simulation/Ecs/Spatial/**`
- `src/CryBits.Simulation/Snapshots/ReplicationJournal.cs`
- `tests/CryBits.Simulation.Tests/Zones/**`
- `tests/CryBits.Simulation.Tests/Ecs/Spatial/**`
- `tests/CryBits.Simulation.Tests/Snapshots/**`

W4-C must be merged first. Do not edit the solution, props, packages, docs, or
other projects.

## Spatial index

One `ZoneSpatialIndex` per zone. No global grid across maps.

```csharp
public sealed class ZoneSpatialIndex
{
    public void Add(EntityHandle handle, in Position position, bool collidable);
    public void Remove(EntityHandle handle);
    public void Move(EntityHandle handle, in Position oldPosition, in Position newPosition, bool collidable);
    public ReadOnlySpan<EntityHandle> QueryChunk(ChunkCoord chunk);
    public void QueryAabb(TileRect bounds, List<EntityHandle> results);
    public void QueryRadius(TilePosition center, int radiusTiles, List<EntityHandle> results);
    public EntityHandle? FindBlockingEntity(MapId map, TilePosition tile);
    public void Clear();
    public int Count { get; }
}
```

Rules:

- Buckets are per `ChunkCoord`; handles are sorted ascending for deterministic
  iteration.
- `TileOccupancy` is per `MapId` and tile index, for collidable entities only.
- `Add`/`Move`/`Remove` are explicit calls from movement/spawn/despawn systems.
  No constructor event subscriptions, no hidden world hooks.
- Duplicate occupancy is an invariant failure (throw in debug, log in release).
- Query results are deterministic even if the internal bucket storage grows.
- `Clear` removes all buckets and occupancy.
- `Validate(World world)` checks that every entity with `Position` is in the
  chunk matching `Position.Tile`, and every collidable entity is in occupancy.

## Replication journal

```csharp
public readonly record struct EntityChange(EntityHandle Handle, BitSet256 ChangedComponents);
public readonly record struct ReplicationFrame(
    Tick Tick, ImmutableArray<EntityChange> Changes, ImmutableArray<StructuralChange> Structural);

public sealed class ReplicationJournal
{
    public ReplicationJournal(int capacity = 256);
    public int Capacity { get; }
    public ReplicationFrame? Latest { get; }
    public void Append(ReplicationFrame frame);
    public bool TryGetSince(Tick baseline, out ImmutableArray<ReplicationFrame> frames);
    public void Clear();
}
```

Rules:

- Append one frame per tick after systems run.
- Frames are ordered by tick; duplicate/older ticks are rejected.
- `TryGetSince(baseline)` returns frames with `Tick > baseline` in ascending
  order, or `false` if the baseline is outside the retained window.
- Changes are coalesced per entity per tick: latest component mask only.
- Structural changes are preserved in order.
- The journal is immutable once appended; consumers cannot mutate frames.
- No networking types, no serialization.

## Zone state

```csharp
public sealed class ZoneState
{
    public ZoneId Id { get; }
    public World World { get; }
    public ContentSnapshot Content { get; }
    public ZoneSpatialIndex Spatial { get; }
    public ReplicationJournal Journal { get; }
    public Tick Tick { get; }

    public void BeginTick(Tick tick, ContentSnapshot content);
    public void EndTick();
}
```

- A zone owns exactly one world, spatial index, journal, and RNG stream set.
- `BeginTick` advances the tick and captures the content snapshot reference.
- `EndTick` appends the frame built from `World.Changes` and clears the change
  set. The scheduler owns system execution; the zone does not run systems yet.
- `Content` is immutable for the tick; a swap happens only at `BeginTick`.
- No static state, no cross-zone references.

## Tests

- Chunk bucket add/remove/move, sorted handle iteration, duplicate rejection.
- AABB and radius queries include boundary tiles and exclude outside.
- Occupancy add/move/remove; blocking lookup; duplicate occupancy failure.
- `Validate` catches a missing or stale position/occupancy entry.
- Journal append/try-get, retention eviction, duplicate/older tick rejection,
  coalescing, structural order.
- Zone begin/end tick captures content and appends exactly one frame.
- All queries are deterministic across insertion orders.

## Acceptance

```bash
dotnet build src/CryBits.Simulation/CryBits.Simulation.csproj -c Debug --nologo
dotnet test tests/CryBits.Simulation.Tests/CryBits.Simulation.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(sim): add deterministic zone spatial index`
2. `feat(sim): add replication journal and zone state`

Each body references `Refs: W4-D`.
