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

## One session per character

A session claims a character when it selects it, and holds the claim until it has queued its
last save. A second session cannot load or delete a claimed character. A new claim waits until
the character has left the world and its saves are stored, so it reads the latest stored copy. A save that fails is not yet retried (E09-11). The
claim lives in memory: one server process owns a database.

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
guessed. None exists yet.

## Scale

One process with many zones is the target. Splitting zones across machines is not
planned; zones already share nothing, so the option stays open.
