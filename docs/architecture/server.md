# Server and simulation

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

Decided in [ADR-073](../decisions/0073-one-map-instance-is-one-zone.md): one running
copy of a map is one zone. A zone has its own entities, random streams, spatial index
and change journal, and shares no mutable state with others.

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

A warp removes the character from one zone and adds it to another between ticks. The
character is always in exactly one place, even if the target zone fails to start.

A map can be copied per party or per player (`copies` in the map file). The simulation only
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
[Security](security.md).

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

## When a system fails

```mermaid
stateDiagram-v2
    Running --> Faulted: a system throws
    Faulted --> Restarting: discard the zone
    Restarting --> Running: rebuild from content
    Restarting --> Closed: failed repeatedly
    Closed --> Running: operator reopens
```

Decided in [ADR-069](../decisions/0069-a-faulted-zone-restarts.md). The zone's players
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

- Characters are saved on a cadence, on logout, on zone change and after important
  events.
- Gameplay state is one JSON document with a section per module
  ([ADR-072](../decisions/0072-modules-own-their-save-data.md)).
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

First measurement: Apple silicon (arm64), 16 GiB, macOS, .NET 11.0.1, 30 ticks a
second, one zone, every player walking. The computer was busy with other work, so
times are upper bounds. Allocation and bytes repeat within a few percent.

| Players | Layout | Tick p99 ms | Allocated per tick | Snapshot bytes per player per tick |
|---:|---|---:|---:|---:|
| 50 | spread | 60 | 0.24 MB | 0.6 kB |
| 50 | one place | 44 | 0.48 MB | 2.2 kB |
| 200 | spread | 32 | 1.1 MB | 0.9 kB |
| 200 | one place | 87 | 6.2 MB | 8.5 kB |
| 500 | spread | 41 | 4.3 MB | 1.8 kB |
| 500 | one place | 702 | 36 MB | 21 kB |

Proposed goals, not yet met in a crowd: tick p99 under 33 ms (one tick) up to 200
players in one place, under 2 kB allocated per player per tick, and one snapshot
per player in one packet. Until then `--check-budgets` fails only on a change for
the worse from the table. Save delay against a real database is not measured yet:
the load test saves to memory.

## Scale

One process with many zones is the target. Splitting zones across machines is not
planned; zones already share nothing, so the option stays open.
