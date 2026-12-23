# ADR-044: Client event-stream contract is the UI boundary

**Status:** accepted · 2026-10-23, amended 2026-12-23

`CryBits.Client.Runtime.ClientRuntime` exposes an immutable, bounded
`ClientEventStream` (`ClientEvent` with shared contract enums, independent cursors,
monotonic sequence + retained floor, overflow counting). `CryBits.Client.UI`
binds to this stream; it must not read protocol or simulation types.

**Amended 2026-12-23:** the client libraries merged into one `Client` project that
references `Contracts`, so `ClientEvent` uses the single contract enums instead of
mirrored copies.

- `ClientEventKind.ReplicaReset` is published before the new spawns when a
  keyframe replaces a non-empty replica. The UI rebuilds its entity map from
  `ReplicaWorld` on reset.
- Zone changes must pair `ReplicaSynchronizer.SetZone()` with
  `ClientRuntime.Reset()` so the stream gap is observable.
- Snapshot-sourced facts (spawn/move/died/despawn) and command rejections are
  published in apply order; decoded server facts (damage/chat/shop/party/trade/
  level-up) enter through `Publish`.
- Held-direction duplicate move commands: the server buffers/acknowledges a
  same-direction command while moving; the client queue currently rejects it
  locally. W8-C must align admission and add a duplicate-command test before
  W8-G/W8-H.
