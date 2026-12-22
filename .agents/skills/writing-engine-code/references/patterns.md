# Patterns

## Contents

- Definitions and components
- ECS reads and writes
- Systems
- Random numbers
- Commands and events
- Results
- Things not to bring back

## Definitions and components

```csharp
public sealed record ItemDefinition : Definition<ItemDefinition>
{
    public required AssetId Icon { get; init; }
    public int MaxStack { get; init; } = 1;
    public ImmutableArray<AttributeModifier> Modifiers { get; init; } = [];
}

public readonly record struct Vitals(int Hp, int Mp, int MaxHp, int MaxMp);
```

Definitions hold data only: no I/O and no serializer types. A component is `unmanaged`: no
`string`, array, class or delegate. Its default value is safe. Saved and wire numbers never
change meaning.

## ECS reads and writes

```csharp
ref readonly var vitals = ref world.Read<Vitals>(handle);
var hp = Math.Max(0, vitals.Hp - damage);
if (hp == vitals.Hp) return;

using var write = world.Write<Vitals>(handle);
write.Value = vitals with { Hp = hp };
```

- Disposing the scope bumps the revision and marks the component dirty. A write that changes
  nothing still does this, so check first.
- Do not add or remove the same component type while a scope is open: disposal throws.
- Structural changes during iteration go through the structural command buffer.

## Systems

```csharp
[System(
    Phase = SystemPhase.Simulation,
    Reads = [typeof(Position), typeof(Combat)],
    Writes = [typeof(Vitals)],
    After = [typeof(MovementSystem)])]
public sealed class CombatSystem : ISystem
{
    public void Execute(in SystemContext context) { }
}
```

Phases in order: `Ingress`, `PreSimulation`, `Simulation`, `PostSimulation`, `GlobalDomain`,
`Replication`, `Persistence`. Use `Cadence` to run every N ticks. A system keeps no world
state in fields.

## Random numbers

```csharp
var seed = DeterministicSeed.Derive(worldSeed, zone, tick, RandomStream.Loot);
var random = DeterministicRandom.Create(seed);
var roll = random.NextInt32(1000);
```

`DeterministicRandom` is a mutable struct: pass it by `ref`, never copy it. Use a named stream
so that one feature's rolls do not change another's.

## Commands and events

```csharp
public readonly record struct UseItem(EntityHandle Actor, byte Slot);
public readonly record struct EntityDied(EntityHandle Entity, EntityHandle Killer, Tick Tick);
```

A command is a request and may be rejected with a reason. An event is a fact, visible from the
next phase. Neither holds a closure or a reference to the world.

## Results

```csharp
public Result<ItemDefinition> Find(ContentId<ItemDefinition> id) =>
    _items.TryGet(id, out var item)
        ? Result<ItemDefinition>.Ok(item)
        : Result<ItemDefinition>.Fail(new Error("content.item.missing", id.ToString()));
```

A rejected command never stops a tick.

## Things not to bring back

Static registries, packet handlers that change the world, a central list of every system or
component, `object.Equals` for change detection, an editor that writes to a live server, and a
client that runs the server's ECS.
