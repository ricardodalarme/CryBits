# W5-G — Protocol and Transport Integration Verification

**Branch:** `feat/w5-g-protocol-integration` · **Worktree:** `.slim/worktrees/w5-g-protocol-integration`

## Scope

Create `tests/CryBits.Protocol.Integration.Tests` (references `Core`, `Protocol`,
`Net`) plus a CI assertion. W5-C, W5-D, W5-E, and W5-F must be merged first.

This project is the only place allowed to reference both `CryBits.Protocol` and
`CryBits.Net`; it exists to prove the seams that neither unit suite can see.

## Why

Unit tests in `Protocol.Tests` and `Net.Tests` use literals for each other's
constants. A field move in W5-C or a channel renumbering in W5-B would leave
both suites green while the wire is broken. This package pins the seams.

## Seam assertions

1. **Frame layout.** `QuicFrameChannelPolicy` reads the W5-C routing byte at
   stream offset 7 and datagram offset 3. Assert those offsets equal
   `FrameCodec`'s header layout (16-byte stream header, 12-byte datagram
   header) by encoding a real frame and comparing bytes.
2. **Channel mapping.** `CryBits.Net.ChannelKind` ↔ generated `MessageChannel`
   is a total, explicit bijection. Assert every value maps and no raw cast
   exists (reflection over the mapper plus a compile-level check).
3. **Declared channel.** For every generated message id, `MessageChannels.Of`
   returns a channel and the frame written with that channel round-trips.
4. **Max lengths.** `FrameCodec.MaxPayloadLength`, the QUIC session limits
   (header-inclusive), and `SnapshotFragmenter` limits agree: a payload at the
   limit frames and transports; one byte more is rejected before writing.
5. **Handshake over loopback.** Drive the full client/server handshake with real
   framed messages over `LoopbackNetwork`; assert every state transition,
   rejection path, and terminal action. The same scenario must pass with the
   frames split across arbitrary buffer boundaries (1..N bytes per read).
6. **Snapshots over the production policy.** Send snapshot frames on
   `ChannelKind.Snapshots` with `DeliveryMode.ReliableOrdered` (ADR-039),
   coalescing to one pending snapshot; assert newest-wins and that a slow
   reader never receives a backlog.
7. **Error mapping.** Feed malformed/truncated/oversized frames through the
   transport; assert structured errors and that no session closes on
   `TruncatedHeader`/`TruncatedPayload` (read-more contract).
8. **Golden wire bytes.** Fixed frame, handshake message, snapshot, fragment,
   and keyframe payloads pinned as byte arrays.

## Fuzz and compatibility

- Deterministic fuzz (fixed seed): random byte sequences through
  `FrameCodec.Read`/`ReadFirst`, `SnapshotCodec.Read`, `KeyframeCodec`, and the
  transport's frame policy must never throw; every failure is a structured
  error with `BytesConsumed == 0` or a documented partial.
- Mutation fuzz: single-byte flips in valid frames must either decode with a
  valid CRC recompute or fail structurally.
- Compatibility matrix: major/schema mismatch fatal; minor + capability;
  content revision mismatch allowed; unknown message id rejected.

## CI

- `CRYBITS_REQUIRE_QUIC=1` (or equivalent) turns a QUIC skip into a failure.
  At least one CI leg must install libmsquic and assert the QUIC skip count is
  zero, so a missing native library cannot silently green the transport.
- The integration project runs on all three OS legs.

## Acceptance

```bash
dotnet build CryBits.slnx -c Debug --nologo
dotnet test tests/CryBits.Protocol.Integration.Tests -c Debug --nologo
CRYBITS_REQUIRE_QUIC=1 dotnet test tests/CryBits.Protocol.Integration.Tests -c Debug --nologo
```

## Commits

1. `test(protocol): pin frame and channel seams`
2. `test(protocol): add loopback handshake and snapshot integration`
3. `test(protocol): add deterministic wire fuzzing`

Each body references `Refs: W5-G`.
