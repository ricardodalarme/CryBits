using System.Security.Cryptography;
using System.Threading.Channels;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Security;

namespace CryBits.Networking.Tests.Security;

/// <summary>A deterministic byte stream for golden vectors: byte i is (seed + i) mod 256.</summary>
internal sealed class CountingRandomSource : ISecureRandomSource
{
    private byte _next;

    public CountingRandomSource(byte start = 1) => _next = start;

    public int BytesProduced { get; private set; }

    public void Fill(Span<byte> destination)
    {
        for (var index = 0; index < destination.Length; index++)
        {
            destination[index] = _next;
            _next++;
            if (_next == 0)
            {
                _next = 1;
            }
        }

        BytesProduced += destination.Length;
    }
}

/// <summary>An immediate in-memory duplex transport for secure-channel tests.</summary>
internal sealed class DuplexChannel : ISessionChannel
{
    private readonly Channel<TransportReceiveResult> _inbound = Channel.CreateUnbounded<TransportReceiveResult>();
    private DuplexChannel? _peer;
    private TransportCloseReason? _closeReason;

    public DuplexChannel(SessionId id) => Id = id;

    public SessionId Id { get; }

    public TransportCapabilities Capabilities => TransportCapabilities.UnreliableSnapshots;

    public string? RemoteAddress => "127.0.0.1";

    public ConnectionMetrics Metrics => default;

    public TransportCloseReason? CloseReason => _closeReason;

    public List<(ChannelKind Channel, byte[] Payload)> Sent { get; } = [];

    public event Action<DuplexChannel, ChannelKind, byte[]>? Tapped;

    public static (DuplexChannel Client, DuplexChannel Server) Pair()
    {
        var client = new DuplexChannel(new SessionId(Guid.Parse("10000000-0000-4000-8000-000000000001")));
        var server = new DuplexChannel(new SessionId(Guid.Parse("10000000-0000-4000-8000-000000000002")));
        client._peer = server;
        server._peer = client;
        return (client, server);
    }

    public ValueTask SendAsync(ReadOnlyMemory<byte> payload, SendOptions options, CancellationToken ct)
    {
        if (_closeReason is not null)
        {
            throw TransportException.Closed(_closeReason.Value);
        }

        byte[] copy = payload.ToArray();
        // Senders run concurrently in tests, and List<T> loses entries without this.
        lock (Sent)
        {
            Sent.Add((options.Channel, copy));
        }

        Tapped?.Invoke(this, options.Channel, copy);
        _peer!.Deliver(TransportReceiveResult.Ok(options.Channel, copy));
        return ValueTask.CompletedTask;
    }

    public void InjectRaw(ChannelKind channel, ReadOnlySpan<byte> payload) =>
        Deliver(TransportReceiveResult.Ok(channel, payload.ToArray()));

    public void InjectToPeer(ChannelKind channel, ReadOnlySpan<byte> payload) =>
        _peer!.Deliver(TransportReceiveResult.Ok(channel, payload.ToArray()));

    public async ValueTask<TransportReceiveResult> ReceiveAsync(CancellationToken ct)
    {
        try
        {
            return await _inbound.Reader.ReadAsync(ct).ConfigureAwait(false);
        }
        catch (ChannelClosedException)
        {
            return TransportReceiveResult.Fail(new TransportError(TransportErrorCode.Closed, "closed"));
        }
    }

    public ValueTask CloseAsync(TransportCloseReason reason)
    {
        _closeReason ??= reason;
        _inbound.Writer.TryComplete();
        if (_peer?._closeReason is null)
        {
            _peer?._closeReason = reason;
            _peer?._inbound.Writer.TryComplete();
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => CloseAsync(TransportCloseReason.Normal);

    private void Deliver(TransportReceiveResult result)
    {
        _inbound.Writer.TryWrite(result);
    }
}
