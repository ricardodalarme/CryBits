# W5-F — QUIC Transport

**Branch:** `feat/w5-f-quic-transport` · **Worktree:** `.slim/worktrees/w5-f-quic-transport`

## Scope

- `src/CryBits.Net/Quic/**`
- `tests/CryBits.Net.Tests/Quic/**`

W5-E and W5-C must be merged first. Do not edit the solution, props, packages,
docs, or other projects. No LiteNetLib.

## Goals

Implement the production `ITransportListener`/`ITransportClient` over
`System.Net.Quic` (MsQuic), preserving the channel semantics established by
W5-E:

- Control and Commands: reliable ordered bidirectional streams.
- Bulk: reliable ordered unidirectional streams (content/asset chunks).
- Snapshots: reliable ordered stream with sender coalescing (ADR-039);
  `SupportsUnreliableSnapshots == false` because the runtime has no datagram API.
- TLS 1.3, ALPN `crybits/1`.
- No custom reliability layer, no raw enum casts.

## Options

```csharp
public sealed class QuicTransportOptions
{
    public string ListenHost { get; init; } = "0.0.0.0";
    public int ListenPort { get; init; } = 7777;
    public string? CertificatePath { get; init; }
    public string? CertificatePassword { get; init; }
    public string? CertificateThumbprint { get; init; }
    public string Alpn { get; init; } = "crybits/1";
    public bool EnableDatagrams { get; init; } = false; // true is rejected
    public int MaxBidirectionalStreams { get; init; } = 8; // >= 3 required
    public int MaxUnidirectionalStreams { get; init; } = 8;
    public int IdleTimeoutSeconds { get; init; } = 30;
    public int HandshakeTimeoutSeconds { get; init; } = 10;
    public int MaxDatagramFrameSize { get; init; } = 1200;
    public string? PinnedServerFingerprint { get; init; }
}
```

- Validate at startup: port range, certificate presence, ALPN non-empty,
  positive stream/datagram limits, timeout ranges.
- Secrets come from configuration/environment; never log the password or
  certificate private key.

## Security

- Server uses a configured X.509 certificate; client validates the chain and/or
  pins the server fingerprint (SHA-256 of the cert).
- TLS 1.3 only; no fallback to insecure transport.
- Authentication happens above QUIC (W5-C handshake), not in the transport.
- Failed TLS/pinning closes with `TransportCloseReason.ProtocolError` and a
  structured error; no partial session is created.
- No password/hash in logs or exception messages.

## Streams and framing

- Control and Commands each use one bidirectional stream per session.
- W5-C frames are written to streams; the transport treats payloads as opaque
  frames.
- Bulk uses one unidirectional stream per transfer; the receiver reads until
  the stream ends and verifies the content hash at the content layer.
- Snapshots are sent as framed stream messages on the snapshots lane and
  coalesced to at most one pending snapshot per session (ADR-039). Datagram
  options are validated but reported unavailable; do not advertise datagram
  support the runtime cannot provide.
- Stream backpressure maps to `TransportErrorCode.Backpressure` when the
  bounded outbound queue is full; no unbounded buffering.

## Lifecycle and metrics

- `AcceptAsync` returns a `QuicSessionChannel` with a stable `SessionId`.
- `ConnectAsync` performs the QUIC handshake with a timeout.
- `CloseAsync` is idempotent; closes streams, then the connection, then the
  listener.
- Map QUIC errors to `TransportErrorCode`/`TransportCloseReason`: timeout,
  connection reset, protocol error, backpressure, closed.
- Metrics: bytes and message counts sent/received. There is no public MsQuic
  statistics API; RTT/jitter are not synthesized and remain 0, and no stream
  count is exposed. Application-level ping/ack owns RTT (ADR-039).
- Graceful shutdown stops accepting, drains sessions for a bounded time, then
  closes.

## Tests

- Self-signed certificate generation in the test fixture.
- Connect/accept, ALPN mismatch, bad certificate/pinning failure.
- Control/Commands round-trip; Bulk unidirectional transfer; datagram
  round-trip and oversize rejection.
- Backpressure: bounded outbound queue; slow reader.
- Close idempotence, close while receive pending, connection reset mapping.
- Graceful shutdown drains.
- Metrics populated from QUIC statistics.
- Skip QUIC integration tests with an explicit reason when the platform/runtime
  does not support QUIC; loopback tests remain mandatory.
- No password/private key in logs or exception strings.
- No LiteNetLib/raw enum casts.

## Acceptance

```bash
dotnet build src/CryBits.Net/CryBits.Net.csproj -c Debug --nologo
dotnet test tests/CryBits.Net.Tests/CryBits.Net.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(net): add quic transport options and certificate validation`
2. `feat(net): add quic listener and session streams`
3. `feat(net): add datagrams backpressure and metrics`
4. `test(net): add quic integration and failure coverage`

Each body references `Refs: W5-F`.

## Transport-edge protocol rules

The transport is the only place these cross-cutting invariants can be enforced.

- `SendOptions.Channel` must equal `FrameHeader.Channel`. `MessageChannels.Of(id)`
  is the authoritative declared channel; the frame channel byte is a routing
  hint. Reject a mismatch before writing.
- `FrameErrorCode.TruncatedHeader`/`TruncatedPayload` mean "read more bytes".
  Every other frame error is fatal. Never close a healthy connection on a
  partial read.
- Map `CryBits.Net.ChannelKind` to the generated `MessageChannel` explicitly.
  No raw enum casts.
- `HandshakeStep.IsRejected`/`IsTerminated` are both terminal; a dispatcher must
  use `IsTerminal` (or check both) and close the channel.
- Never log a peer `ProtocolRejection.Detail` verbatim: it is untrusted,
  unbounded, and may echo secrets or control characters. Log the numeric code
  and a bounded snippet.
