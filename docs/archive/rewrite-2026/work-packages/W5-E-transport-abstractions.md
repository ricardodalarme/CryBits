# W5-E — Transport Abstractions and Deterministic Loopback

**Branch:** `feat/w5-e-transport-abstractions` · **Worktree:** `.slim/worktrees/w5-e-transport-abstractions`

## Scope

- `src/CryBits.Net/Abstractions/**`
- `src/CryBits.Net/Channels/**`
- `src/CryBits.Net/Loopback/**`
- `src/CryBits.Net/Diagnostics/**`
- `tests/CryBits.Net.Tests/**`

W1-B must be merged first. Do not edit the solution, props, packages, docs, or
other projects. `CryBits.Net` references `Core` only. No QUIC yet.

## Abstractions

```csharp
public readonly record struct SessionId(Guid Value);
public readonly record struct TransportAddress(string Host, int Port);

public enum ChannelKind { Control, Commands, Bulk, Snapshots }
public enum DeliveryMode { ReliableOrdered, ReliableUnordered, UnreliableSequenced, Unreliable }
public enum TransportCloseReason { Normal, Timeout, ProtocolError, ServerShutdown, NetworkError }

public readonly record struct SendOptions(ChannelKind Channel, DeliveryMode Delivery);

public readonly record struct ConnectionMetrics(
    long BytesSent, long BytesReceived, long PacketsSent, long PacketsReceived,
    long PacketsLost, int RoundTripMilliseconds, int JitterMilliseconds);

public readonly record struct TransportReceiveResult(
    bool Success, ChannelKind Channel, ReadOnlyMemory<byte> Payload,
    TransportError? Error);

public readonly record struct TransportError(TransportErrorCode Code, string Message);

public enum TransportErrorCode
{
    None, Closed, Timeout, Backpressure, Malformed, Unsupported, Internal
}

public interface ISessionChannel : IAsyncDisposable
{
    SessionId Id { get; }
    ConnectionMetrics Metrics { get; }
    ValueTask SendAsync(ReadOnlyMemory<byte> payload, SendOptions options, CancellationToken ct);
    ValueTask<TransportReceiveResult> ReceiveAsync(CancellationToken ct);
    ValueTask CloseAsync(TransportCloseReason reason);
}

public interface ITransportListener : IAsyncDisposable
{
    TransportAddress LocalAddress { get; }
    ValueTask<ISessionChannel> AcceptAsync(CancellationToken ct);
}

public interface ITransportClient : IAsyncDisposable
{
    ValueTask<ISessionChannel> ConnectAsync(TransportAddress address, CancellationToken ct);
}
```

Rules:

- Payloads are opaque bytes; framing is W5-C.
- Channel isolation: a full bulk stream must not block control/commands.
- Bounded queues apply backpressure; `SendAsync` awaits or returns
  `TransportErrorCode.Backpressure` according to the channel policy.
- Close is idempotent; `ReceiveAsync` after close returns `Closed`, never hangs.
- No `System.Random`, wall clock, or platform sockets in abstractions/loopback.
- No LiteNetLib.

## Loopback transport

```csharp
public sealed class LoopbackNetwork
{
    public LoopbackTransportListener CreateListener(TransportAddress address);
    public ITransportClient CreateClient(ulong faultSeed = 0);
    public void Pump(TimeSpan delta);
}
```

- In-memory, deterministic, virtual-time delivery.
- Configurable latency, jitter, loss, duplication, reorder, and MTU fragment
  simulation.
- Fault injection uses `DeterministicRandom` seeded per network.
- Reliable modes retransmit on the next pump; unreliable modes drop.
- Sequence numbers per channel.
- Metrics are updated deterministically.
- Tests can drive server and client tick order explicitly.

## Tests

- Connect/accept; send/receive control, commands, bulk, snapshots.
- Reliable ordered vs unordered; unreliable sequenced drops old packets.
- Bulk traffic does not block control/commands.
- Backpressure: bounded queue, await vs explicit error.
- Close idempotence; receive-after-close; disconnect during send.
- Fault injection: drop, duplicate, reorder, delay, MTU fragment; deterministic
  with a fixed seed.
- Metrics: bytes/packets/loss/RTT/jitter.
- No wall clock/System.Random in the loopback path.
- Same fault seed -> identical delivery trace.

## Acceptance

```bash
dotnet build src/CryBits.Net/CryBits.Net.csproj -c Debug --nologo
dotnet test tests/CryBits.Net.Tests/CryBits.Net.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(net): add transport contracts and channel semantics`
2. `feat(net): add deterministic loopback transport`
3. `test(net): add fault injection and backpressure coverage`

Each body references `Refs: W5-E`.
