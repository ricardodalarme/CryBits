---
title: "Server and simulation"
---

## One tick

The server advances 30 times per second.

```mermaid
flowchart LR
    q[("Command queue")] --> val["Validate<br/>owner, rate, bounds"]
    val --> sim["Run systems<br/>per zone, in order"]
    sim --> commit["Commit<br/>record changes"]
    commit --> rep["Send snapshots<br/>and events"]
    commit --> save[("Save queue")]
    save -.->|background| db[("Database")]
```

Only the middle part changes the world. Network threads fill the first queue; a
background worker drains the last one.

## Zones

Decided in [ADR-073](https://github.com/ricardodalarme/CryBits/blob/main/docs/decisions/0073-one-map-instance-is-one-zone.md): one running
copy of a map is one zone. A zone has its own entities, random streams, spatial index
and change table, and shares no mutable state with others.

```mermaid
flowchart TB
    dir["Zone directory<br/>starts, stops and finds zones"]
    dir --> town["Town"]
    dir --> d1["Dungeon, party A"]
    dir --> d2["Dungeon, party B"]
    town -->|warp| dir
    global["World services<br/>parties, chat, world variables"]
    town <--> global
    d1 <--> global
```

`GameWorld`, in the simulation, holds the running zones: it builds them from a layout, runs a
tick that commits or is cancelled, carries entities between zones, keeps the map copies and hashes
the world. It has no clock, network or database, so a test runs it without the server. The server
drives it and supplies the durable side of a tick (`IZoneEffects`); the built-in travel rules are
in `Gameplay.Server`.

A warp removes the character from one zone and adds it to another between ticks. The
character is always in exactly one place, even if the target zone fails to start.

A map can be copied per party or per player (`copy` in the map file). The simulation only
asks to go to a map; the server picks or opens the copy. A copy is a zone that runs that one
map. It closes when it has been empty for the map's reset time, or when its party ends, and
at most `MaxMapCopies` are open. Leaving the party sends a character to the map's entrance.
Copies are not saved: a character that logs in without its copy starts at the entrance.

## One session per character

A session claims a character when it selects it, and holds the claim until it has queued its
last save. A second session cannot load or delete a claimed character. A new claim waits until
the character has left the world and its saves are stored, so it reads the latest stored copy. A save that fails is not yet retried (E09-11). The
claim lives in memory: one server process owns a database.

A session enters with a verified connect token from the TLS login endpoint; passwords never
reach the game connection. Account security changes end every session for the account. See
[Security](/architecture/security/).

Health is degraded while a save is failing and being retried, also before shutdown.

## Entities and systems

- An entity is a handle. Components are immutable unmanaged structs.
- Writes go through `world.Write<T>(handle)`, which records the change. Snapshots,
  saving and state hashes all depend on that record.
- Systems declare phase, reads, writes and order. The graph is checked at startup.
- Commands are requests. Events are facts, visible from the next phase.

## Identity

| Id | Lives for | Used by |
|---|---|---|
| `EntityKey` | forever | saves, logs |
| `EntityHandle` | while the entity exists in a zone | systems |
| `WireEntityId` | one connection | packets |

## What players are told

The zone keeps a change table: for every entity and component, the tick it was last written. A
snapshot holds what was written since the tick the client last confirmed, so a client far behind
gets a larger update, not a full one. What players see of another entity is built once per tick;
only the owner's private part is built per player.

A tick that fails leaves writes the table never heard of. The zone raises its epoch, and every
player whose confirmed snapshot is from an earlier epoch gets a full one.

## When a system fails

```mermaid
stateDiagram-v2
    Running --> Faulted: a system throws
    Faulted --> Restarting: discard the zone
    Restarting --> Running: rebuild from content
    Restarting --> Closed: failed repeatedly
    Closed --> Running: operator reopens
```

Decided in [ADR-069](https://github.com/ricardodalarme/CryBits/blob/main/docs/decisions/0069-a-faulted-zone-restarts.md). The zone's players
are disconnected and return to their last good snapshot when they log in again. Three
faults within five minutes close the zone until the server restarts.

## Saving

```mermaid
sequenceDiagram
    participant Z as Zone tick
    participant Q as Bounded queue
    participant W as Save worker
    participant D as Database
    Z->>Q: immutable character snapshot
    W->>Q: take newest per character
    W->>D: write if version matches
    alt conflict or failure
        W->>W: retry, then alert
    end
```

- State that belongs to no entity, such as parties and world variables, implements `ISavedState`.
  The server saves what changed every two seconds and on shutdown, and reads it back at start. A
  restored party has every member offline until they log in.
- A character is offered to the save queue on every tick it changes. A character who only walked
  moves the last record; nothing else is built again.
- There is one save queue. A change waits at most the debounce time, however often the character
  changes again. A save the worker refuses goes back to the queue. When the queue is full a routine
  save is offered again later, and the save of someone leaving is accepted anyway.
- A character is a row (name, class, place, level, played time), its goods (bag, equipment and
  items owed) and one named, versioned section per saved component
  ([ADR-072](https://github.com/ricardodalarme/CryBits/blob/main/docs/decisions/0072-modules-own-their-save-data.md)). Goods stay typed because item
  history, restores and trades edit them.
- A character whose section cannot be read, or that lacks its vitals or progression, does not enter
  the world, so no default is ever saved over what is stored.
- A trade writes both characters in one transaction. Players see "trade complete"
  only after it commits.
- On shutdown: stop logins, stop commands, save everyone, stop zones, close.

## Measuring

Each zone reports tick time, systems over budget, entities, command queue length,
snapshot bytes per player and save delay. Budgets are set from a benchmark, not
guessed:

```bash
dotnet run -c Release --project benchmarks/CryBits.Benchmarks                       # load table
dotnet run -c Release --project benchmarks/CryBits.Benchmarks -- --check-budgets    # fails above budget
dotnet run -c Release --project benchmarks/CryBits.Benchmarks -- --micro            # single parts
```

Measured 2026-12-25 on an Apple M5, .NET 11, 30 ticks a second, one zone, every player walking,
sending the way the UDP transport does. Two runs.

| Players | Layout | Tick p50 ms | Allocated per tick | Snapshot bytes per player per tick |
|---:|---|---:|---:|---:|
| 50 | spread | 2–5 | 0.2 MB | 0.6 kB |
| 50 | one place | 2–3 | 0.2 MB | 1.1 kB |
| 200 | spread | 4 | 0.8 MB | 0.9 kB |
| 200 | one place | 10 | 1.1 MB | 1.1 kB |
| 500 | spread | 11–12 | 2.1 MB | 1.1 kB |
| 500 | one place | 48–53 | 4.0 MB | 1.1 kB |

With 500 players in one place a tick still takes longer than the 33 ms it has. That is the next
goal. Save delay against a real database is not measured yet: the load
test saves to memory. `--check-budgets` fails only on a change for the worse: allocation or bytes
about 25% above this table, or a tick several times slower.

## Scale

One process with many zones is the target. Splitting zones across machines is not
planned; zones already share nothing, so the option stays open.
