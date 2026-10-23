# W5-D — Snapshot, Delta, and Keyframe Protocol

**Branch:** `feat/w5-d-snapshot-protocol` · **Worktree:** `.slim/worktrees/w5-d-snapshot-protocol`

## Scope

- `src/CryBits.Protocol/Snapshots/**`
- `tests/CryBits.Protocol.Tests/Snapshots/**`

W5-C and W3-B must be merged first. Do not edit the solution, props, packages,
docs, or other projects.

## Snapshot shape

Wire snapshot DTOs are Protocol-local (`CryBits.Protocol.Snapshots`). `CryBits.Protocol`
must not reference `Simulation.Contracts` (layer inversion); the server maps its
simulation snapshot contracts to these wire DTOs before encoding. The wire
shapes are:

```text
Snapshot
├── Header
│   ├── server_tick        : u64
│   ├── snapshot_seq       : u32
│   ├── baseline_seq       : u32
│   ├── ack_input_seq      : u32
│   ├── zone_id            : uuid
│   └── flags              : u8
├── Aliases
│   └── [wire_id: u32, entity_key: uuid] (spawn/alias changes only)
├── Spawns
│   └── [wire_id, kind, component_set]
├── Updates
│   └── [wire_id, changed_component_mask, component_set]
└── Despawns
    └── [wire_id]
```

Rules:

- Spawns are all-or-nothing; required components for the kind must be present.
- Updates carry the component mask and only the changed components.
- Large components (inventory) use a changed-field mask and changed entries.
- Despawns are explicit and ordered after updates.
- Baseline is the last snapshot the client acked. If the baseline is outside the
  server journal, the server sends a keyframe instead.
- `ack_input_seq` is the last client command sequence processed for that player.
- Unknown component IDs are skipped safely (forward compatibility); unknown
  entity aliases are a protocol error.
- The server maps `Simulation.Contracts` snapshot/event data to these wire
  DTOs; no Simulation type is referenced by `CryBits.Protocol`.
- `SnapshotFragment` count is 1..64.
- No snapshot is sent for a zone the client has not marked `ZoneReady`.

## Codec API

```csharp
public readonly record struct SnapshotHeader(
    ulong ServerTick, uint SnapshotSequence, uint BaselineSequence,
    uint AckInputSequence, ZoneId Zone, SnapshotFlags Flags);

public readonly record struct EntitySpawnSnapshot(
    WireEntityId Id, EntityKey Key, EntityKind Kind, ReadOnlyMemory<byte> Components);

public readonly record struct EntityUpdateSnapshot(
    WireEntityId Id, ulong ComponentMask, ReadOnlyMemory<byte> Components);

public readonly record struct EntityDespawnSnapshot(WireEntityId Id);

public static class SnapshotCodec
{
    public static void Write(IBufferWriter<byte> writer, in SnapshotHeader header,
        ReadOnlySpan<EntitySpawnSnapshot> spawns,
        ReadOnlySpan<EntityUpdateSnapshot> updates,
        ReadOnlySpan<EntityDespawnSnapshot> despawns);
    public static SnapshotReadResult Read(ReadOnlySequence<byte> payload);
}

public readonly record struct SnapshotReadResult(
    bool Success, SnapshotHeader Header,
    IReadOnlyList<EntitySpawnSnapshot> Spawns,
    IReadOnlyList<EntityUpdateSnapshot> Updates,
    IReadOnlyList<EntityDespawnSnapshot> Despawns,
    SnapshotError? Error);
```

## Fragmentation

- MTU-sized fragments: `SnapshotFragment(seq, fragment_index, fragment_count, payload)`.
- The receiver reassembles within a short window (e.g. 250 ms) and drops
  incomplete snapshots.
- `fragment_index` is zero-based; `fragment_count` is 1..64.
- Duplicate/overlapping fragments are idempotent.
- A newer snapshot supersedes older incomplete ones.

## Keyframes

- `KeyframeRequest(zone_id, last_snapshot_seq)` is a control-channel command.
- `KeyframeResponse(zone_id, snapshot_seq, payload)` is reliable and contains a
  full zone snapshot (may be fragmented over bulk).
- The client applies a keyframe atomically and resets its baseline.
- A keyframe request always receives a response or a structured error (e.g.
  unknown zone, not ready).

## Delta rules

- Encode changes from `baseline_seq` to current tick.
- Coalesce multiple writes to the same component; send the latest value.
- Never mutate the observer's known-entity set during encoding; alias
  visibility is explicit.
- Bandwidth budget: prioritize local player, party, nearby chunks; defer
  lower-priority updates to a later snapshot. Deferred changes remain in the
  journal.
- Slow clients receive fewer snapshots or a reduced interest radius; the tick
  never blocks on a client.

## Tests

- Empty snapshot, spawn-only, update-only, despawn-only, mixed.
- All component kinds; inventory field masks.
- Baseline gap -> keyframe path.
- Fragment reassembly: in order, out of order, duplicate, missing, oversized.
- Keyframe request/response and reset.
- Unknown component id skip; unknown alias rejection.
- Spawn missing required component -> structured error.
- Bandwidth/deferral policy unit tests with a fake observer.
- No mutation of the observer known-entity set during encode.
- Round-trip determinism: same snapshot input -> identical bytes.

## Acceptance

```bash
dotnet build src/CryBits.Protocol/CryBits.Protocol.csproj -c Debug --nologo
dotnet test tests/CryBits.Protocol.Tests/CryBits.Protocol.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(protocol): add snapshot and delta codec`
2. `feat(protocol): add snapshot fragmentation and reassembly`
3. `feat(protocol): add keyframe request and response`

Each body references `Refs: W5-D`.
