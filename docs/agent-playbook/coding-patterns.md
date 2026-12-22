# Coding Patterns

These are the canonical patterns for target code. Match them unless the work
package documents a deliberate exception.

## Immutable state

```csharp
public readonly record struct Vitals(int Hp, int Mp, int MaxHp, int MaxMp);

public sealed record ItemDefinition : Definition<ItemDefinition>
{
    public required AssetId Icon { get; init; }
    public int MaxStack { get; init; } = 1;
    public ImmutableArray<AttributeModifier> Modifiers { get; init; } = [];
}
```

Rules:

- `readonly record struct` for value state, `sealed record` for definitions.
- No public setters. No mutable collections exposed.
- Optional references are nullable typed IDs, never `Guid.Empty`.

## Unmanaged components

```csharp
public readonly struct Position
{
    public readonly MapId Map;
    public readonly TilePosition Tile;
    public readonly WorldPosition World;
    public readonly Direction Facing;

    public Position(MapId map, TilePosition tile, WorldPosition world, Direction facing)
    {
        Map = map;
        Tile = tile;
        World = world;
        Facing = facing;
    }
}
```

- No `string`, arrays, lists, class fields, or delegates.
- Bounded collections use `[InlineArray]`, bit-packing, or fixed strings.
- Enums are explicit and stable; never renumber a persisted or wire enum.

## Scoped writes

```csharp
using var writer = world.Write<Vitals>(handle);
writer.Value = new Vitals(hp - damage, mp, maxHp, maxMp);
// Dispose bumps the component revision and marks the entity dirty.
```

- Reads return `ref readonly` or `in`.
- There is no public mutable column and no `Set` bypass.
- A no-op write still bumps the revision; systems should avoid no-op writes.

## Systems

```csharp
[System(
    Phase = SystemPhase.Simulation,
    Reads = [typeof(Position), typeof(Combat)],
    Writes = [typeof(Vitals)],
    After = [typeof(MovementSystem)],
    Before = [typeof(DeathSystem)])]
public sealed class CombatSystem : ISystem
{
    public void Execute(in TickContext context) { /* ... */ }
}
```

- The graph validates reads/writes/order at startup.
- Undeclared writes fail in debug and at graph construction.
- No `_lastTick` fields; use scheduler metadata and `TickContext`.
- No system mutates the world outside its declared write set.

## Determinism

```csharp
var rng = DeterministicRandom.Create(
    DeterministicSeed.Derive(worldSeed, zone.Id, context.Tick, RandomStream.Loot));

var roll = rng.NextInt32(1000);
```

- Integer-only simulation math.
- Named streams prevent one system's consumption from changing another's output.
- Replays must produce identical state hashes on every OS.
- Floats are allowed only in presentation/interpolation.

## Commands and events

```csharp
public readonly record struct MoveCommand(
    EntityHandle Actor, uint Sequence, Direction Direction, MovementMode Mode);

public readonly record struct EntityMovedEvent(
    EntityHandle Entity, TilePosition From, TilePosition To,
    WorldPosition World, Direction Facing, Tick Tick);
```

- Commands are requests and can be rejected with a stable reason code.
- Events are immutable facts with a tick.
- Commands are buffered by phase; events are visible in the next phase unless a
  system explicitly declares same-phase consumption.
- No closures, no `Action<World>`, no per-command allocations.

## Identity

- `EntityKey` (UUIDv7): durable, cross-zone, persisted.
- `EntityHandle` (index + generation): process/zone-local ECS handle.
- `WireEntityId` (uint): session-scoped alias for replication and client
  commands.
- `EntityHandle.None` and `WireEntityId.None` are explicit. Never use `default`
  as a sentinel.

## Results and errors

```csharp
public Result<ItemDefinition> FindItem(ContentId<ItemDefinition> id) =>
    _items.TryGet(id, out var item)
        ? Result<ItemDefinition>.Ok(item)
        : Result<ItemDefinition>.Fail(new Error("content.item.missing", id.ToString()));
```

- Expected failures use `Result<T>`, not exceptions.
- Exceptions are for programmer errors and invariant violations.
- Command rejections become `CommandRejectedEvent`; they never abort a tick.

## Allocation discipline

- Hot paths use spans, `ArrayPool<T>`, and reusable buffers.
- No LINQ in per-tick simulation paths.
- No `string` formatting in hot paths; use structured logging or cached strings.
- Measure before optimizing; benchmarks are tracked in E10.

## Async and threads

- Tick loop is single-threaded per zone.
- Auth, content download, and persistence run off-tick.
- No `async void`. No `.Result`/`.Wait()` on the tick thread.
- Cross-zone communication goes through `IZoneBus`, not shared mutable memory.

## Content

- Definitions are pure model objects. No attributes, no I/O.
- Validation produces diagnostics with stable codes and source locations.
- Runtime consumes immutable `ContentSnapshot`; it never reads loose JSON.
- Editors build a `ContentWorkspace` against a base revision and publish a
  candidate bundle.

## Persistence

- Repository interfaces live in `Persistence`; EF Core types stay in the
  provider project.
- Character state is a generated, versioned document with optimistic
  concurrency.
- Critical trades write an outbox record before success is emitted.
- Migrations are explicit and checked in.

## UI and rendering

- In the client, MonoGame owns the window, input and audio, and Gum draws the interface
  (ADR-077). In the editor, Avalonia owns all of these.
- Interface code reads named values and sends commands. It never changes game state.
- `Rendering` emits a renderer-agnostic draw list; `Rendering.MonoGame` executes
  it. No MonoGame types leak into presentation/gameplay.
- Editors use Avalonia + SkiaSharp, not MonoGame.

## Anti-patterns (do not reintroduce)

- Static `Globals.Config`, `ServerContext`, static packet dispatchers.
- Global registries populated by hand at startup.
- `object.Equals` as change detection.
- Constructor-installed event subscriptions that maintain spatial state.
- Monotonic `long` entity IDs without generation.
- `List<ISimulationSystem>` as the only statement of gameplay order.
- Packet handlers that call `World.Set` or repositories.
- Client code that constructs the server ECS.
- Editors that write into the live server content directory.
