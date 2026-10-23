---
name: crybits-code
description: Canonical C# coding patterns for the CryBits target engine. Load before writing code in src/CryBits.*. Covers immutable structs and records, unmanaged components, scoped ECS writes, integer determinism, commands/events, allocation discipline, result types, DI/options, and xUnit v3 testing.
license: MIT
---

# CryBits C# Patterns

Binding contract: `AGENTS.md`. Full examples:
`docs/agent-playbook/coding-patterns.md`.

## State

- `readonly record struct` for value state.
- `sealed record` with `init` properties for definitions and documents.
- `ImmutableArray<T>` for collections; `[]` for empty defaults.
- No public setters, no mutable collections exposed, no static mutable state.
- Optional references are nullable typed IDs, never `Guid.Empty`.

## Components

```csharp
public readonly struct Vitals
{
    public readonly int Hp;
    public readonly int Mp;
    public readonly int MaxHp;
    public readonly int MaxMp;

    public Vitals(int hp, int mp, int maxHp, int maxMp) { /* ... */ }
}
```

- Must be `unmanaged`: no `string`, arrays, lists, classes, delegates.
- Bounded collections: `[InlineArray]`, bit-packing, or fixed strings.
- Stable IDs. Never renumber a persisted/wire enum.
- Default values are safe and meaningful; `None` is explicit.

## ECS writes

```csharp
using var writer = world.Write<Vitals>(handle);
writer.Value = new Vitals(hp - damage, mp, maxHp, maxMp);
```

- Reads are `ref readonly`/`in`.
- The scoped writer bumps the revision and marks dirty on dispose.
- No public mutable column, no `Set` bypass, no direct registry access.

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
    public void Execute(in TickContext context) { }
}
```

- Declare phase, reads, writes, ordering.
- No `_lastTick` fields. Use `TickContext`.
- No undeclared writes. No LINQ or allocations in per-tick paths.

## Determinism

- Integer-only authoritative math.
- `DeterministicRandom.Create(DeterministicSeed.Derive(worldSeed, zone, tick, stream))`.
- Named streams: Loot, Ai, Spawn, Combat, Weather, Party, Trade, Chat, Content.
- No `System.Random`, wall clock, `Guid.NewGuid`, or `DateTime.UtcNow`.
- Floats only in presentation/interpolation.
- Every deterministic behavior has a fixed-seed test and a state hash.

## Commands and events

```csharp
public readonly record struct MoveCommand(
    EntityHandle Actor, uint Sequence, Direction Direction, MovementMode Mode);

public readonly record struct EntityMovedEvent(
    EntityHandle Entity, TilePosition From, TilePosition To,
    WorldPosition World, Direction Facing, Tick Tick);
```

- Commands are requests and can be rejected with a reason code.
- Events are immutable facts with a tick.
- No closures, no `Action<World>`, no per-command allocations.
- Same-tick event visibility is explicit, not incidental.

## Errors

```csharp
public Result<ItemDefinition> Find(ContentId<ItemDefinition> id) =>
    _items.TryGet(id, out var item)
        ? Result<ItemDefinition>.Ok(item)
        : Result<ItemDefinition>.Fail(new Error("content.item.missing", id.ToString()));
```

- Expected failures use `Result<T>`.
- Exceptions are programmer errors/invariant violations.
- Command rejections are events; they never abort a tick.

## Allocation

- Spans, `ArrayPool<T>`, reusable buffers in hot paths.
- No LINQ in simulation.
- No string formatting in hot paths.
- Measure before optimizing.

## Async and threads

- One tick thread per zone.
- Auth, content download, and persistence are off-tick.
- No `async void`, no `.Result`/`.Wait()` on the tick thread.
- Cross-zone work goes through `IZoneBus`.

## Tests

- xUnit v3 on Microsoft.Testing.Platform.
- `dotnet test CryBits.slnx -c Debug --no-build`.
- Test behavior and boundaries, not implementation details.
- Unmanaged component assertions, negative coordinates, overflow, stale handles,
  duplicate IDs, malformed inputs.
- Determinism: fixed seed + expected state hash.
