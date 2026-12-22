# W8-A/B/C — Client Replica, Runtime, Prediction, and Reconciliation

**Branch:** `feat/w8-a-client-replica` · **Worktree:** `.slim/worktrees/w8-a-client-replica`

## Scope

Create `CryBits.Presentation` and `CryBits.Client.Runtime` (orchestrator
scaffolds projects/solution), plus tests:

- `src/CryBits.Presentation/Views/**`
- `src/CryBits.Presentation/Interpolation/**`
- `src/CryBits.Presentation/Camera/**`
- `src/CryBits.Client.Runtime/Connection/**`
- `src/CryBits.Client.Runtime/Replication/**`
- `src/CryBits.Client.Runtime/Prediction/**`
- `src/CryBits.Client.Runtime/Content/**`
- `src/CryBits.Client.Runtime/Input/**`
- `src/CryBits.Client.Runtime/Diagnostics/**`
- `tests/CryBits.Client.Tests/Replication/**`
- `tests/CryBits.Client.Tests/Prediction/**`
- `tests/CryBits.Client.Tests/Connection/**`

W5-D and W3-C must be merged first. Do not edit the solution, props, packages,
docs, or other projects. `Client.Runtime` must not reference
`CryBits.Simulation`.

## Presentation (view state)

`ReplicaWorld` stores presentation state only:

```csharp
public sealed class ReplicaWorld
{
    public uint LastSnapshotSequence { get; }
    public uint LastAckedInputSequence { get; }
    public bool TryGet(WireEntityId id, out ReplicaEntity entity);
    public bool TryGet(EntityKey key, out ReplicaEntity entity);
    public IReadOnlyCollection<ReplicaEntity> Entities { get; }
    public void Apply(SnapshotApplyResult snapshot);
    public void Reset();
}

public sealed class ReplicaEntity
{
    public WireEntityId WireId { get; }
    public EntityKey Key { get; }
    public EntityKind Kind { get; }
    public PositionView Position { get; }
    public VitalsView Vitals { get; }
    public AppearanceView Appearance { get; }
    public InventoryView? Inventory { get; }
    public SnapshotHistory<PositionView> PositionHistory { get; }
}
```

- Keyed by `WireEntityId`, secondary index by `EntityKey`.
- View types are generated/contracts; no component storage, no ECS.
- `Apply` is atomic: validates the sequence, applies despawns/spawns/updates,
  drops older snapshots, and records the ack.
- Spawns are all-or-nothing; unknown required components reject the spawn.
- Keyframe resets the replica and baseline.
- Remote entities keep 2–3 authoritative samples for interpolation.
- Local player is rendered from `PredictedPlayerState`, not history.

## Client runtime

`ClientSession` state machine:

```
Disconnected -> Connecting -> Handshaking -> Authenticating
 -> CharacterSelect -> LoadingContent -> EnteringZone -> Active
 -> Draining -> Disconnected
```

- Handshake uses W5-C; content manifest/cache uses `Content.Format`/`Content.Client`.
- Content cache is content-addressed (`cache/content/<revision>/<hash>`),
  read-only to the server, LRU-evicted with a budget.
- Snapshot decode is W5-D; the runtime never trusts server-provided positions for
  the local player without reconciliation.
- `ClientRuntime` exposes immutable event streams for UI/audio (damage, chat,
  shop, party, trade, level-up).
- No database, no content compiler, no server references.

## Input and prediction

```csharp
public readonly record struct InputFrame(
    Direction? MoveDirection, MovementMode MoveMode,
    bool AttackPressed, int? UseHotbarSlot, int? UseItemSlot);
```

- `InputRouter` merges keyboard/mouse/gamepad and respects Avalonia UI focus.
- `CommandGenerator` samples input at 30 Hz and emits `MoveCommand` etc. with a
  monotonic `uint Sequence`.
- `PredictionQueue` stores unacked commands.
- Apply `MovementKernel` immediately for the local player; render the predicted
  position.
- On snapshot:
  - drop commands with `Sequence <= AckInputSequence`,
  - reset the predicted state to the authoritative position at that sequence,
  - replay unacked commands through the kernel,
  - if the visual delta exceeds a threshold, smooth the correction over
    100–200 ms (visual only).
- `CommandRejectedEvent` removes/replays the rejected command and forces a
  correction.
- No full rollback of remote entities; they interpolate.
- Sequence wrap is an error; reconnect resets the sequence.

## Content switching

- `ContentRevisionChanged` -> fetch changed assets/chunks by hash -> stage ->
  activate between frames.
- No partial map; the new revision is atomic.
- Offline mode uses the same bundle format from a local store.
- Cache entries are verified with SHA-256 before use.

## Tests

- Replica apply: spawn/update/despawn, out-of-order snapshot drop, keyframe reset,
  alias/key indexes, unknown component rejection.
- Interpolation at 0/0.5/1 between samples; render time clamp.
- Prediction: command replay, server correction, rejected command, latency/loss
  scenarios, no drift after 1000 ticks.
- Sequence monotonicity and reconnect reset.
- Content cache hit/miss/verify/evict/revision switch.
- Session state machine happy path and every invalid transition.
- No `CryBits.Simulation` reference; architecture test passes.
- No wall clock in prediction; fixed tick only.

## Acceptance

```bash
dotnet build src/CryBits.Client.Runtime/CryBits.Client.Runtime.csproj -c Debug --nologo
dotnet test tests/CryBits.Client.Tests/CryBits.Client.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(client): add presentation replica and interpolation`
2. `feat(client): add runtime connection and content cache`
3. `feat(client): add input prediction and reconciliation`

Each body references `Refs: W8-A`, `W8-B`, or `W8-C`.
