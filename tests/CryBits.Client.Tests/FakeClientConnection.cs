using System.Collections.Concurrent;
using System.Threading.Channels;
using CryBits.Client.Connection;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;

namespace CryBits.Client.Tests;

/// <summary>A deterministic in-memory client connection with a scripted inbound sequence.</summary>
internal sealed class FakeClientConnection : IClientConnection
{
    private readonly Channel<ClientInboundFrame> _inbound = Channel.CreateUnbounded<ClientInboundFrame>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

    public ConcurrentQueue<SentFrame> Sends { get; } = new();

    /// <summary>Every framed payload sent, with its exact transport channel and raw bytes.</summary>
    public ConcurrentQueue<(ChannelKind Channel, byte[] Payload)> RawSends { get; } = new();

    /// <summary>When set, command sends wait for this gate before reaching the outbound queue.</summary>
    public TaskCompletionSource? CommandGate { get; set; }

    public bool IsConnected { get; private set; } = true;

    public Guid TransportSessionId { get; } = Guid.Parse("99999999-9999-9999-9999-999999999999");

    public void Enqueue<T>(ushort messageId, MessageChannel channel, T message)
        where T : struct
    {
        var payload = new System.Buffers.ArrayBufferWriter<byte>(64);
        Assert.True(MessageRegistry.TryWrite(messageId, message, payload));
        EnqueueRaw(ChannelKind.Control, messageId, channel, payload.WrittenSpan.ToArray());
    }

    public void EnqueueRaw(
        ChannelKind transportChannel,
        ushort messageId,
        MessageChannel channel,
        ReadOnlySpan<byte> payload)
        => Assert.True(
            _inbound.Writer.TryWrite(
                new ClientInboundFrame(transportChannel, messageId, channel, 0, payload.ToArray())));

    public async ValueTask<ClientReceiveResult> ReceiveAsync(CancellationToken ct)
    {
        try
        {
            ClientInboundFrame frame = await _inbound.Reader.ReadAsync(ct).ConfigureAwait(false);
            return ClientReceiveResult.Ok(frame);
        }
        catch (ChannelClosedException)
        {
            return ClientReceiveResult.Fail("closed");
        }
    }

    public ValueTask SendControlAsync(ushort messageId, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        Sends.Enqueue(new SentFrame(MessageChannel.Control, messageId, 0, payload.ToArray()));
        return ValueTask.CompletedTask;
    }

    public ValueTask SendCommandAsync(ushort messageId, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        Sends.Enqueue(new SentFrame(MessageChannel.Commands, messageId, 0, payload.ToArray()));
        return ValueTask.CompletedTask;
    }

    public ValueTask SendBulkAsync(ushort messageId, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        Sends.Enqueue(new SentFrame(MessageChannel.Bulk, messageId, 0, payload.ToArray()));
        return ValueTask.CompletedTask;
    }

    public async ValueTask SendFramedAsync(
        ChannelKind channel,
        ReadOnlyMemory<byte> framedPayload,
        CancellationToken ct)
    {
        if (CommandGate is { } gate)
        {
            await gate.Task.WaitAsync(ct).ConfigureAwait(false);
        }

        RawSends.Enqueue((channel, framedPayload.ToArray()));
        System.Buffers.ReadOnlySequence<byte> remaining =
            new(framedPayload.ToArray());
        while (remaining.Length > 0)
        {
            FrameReadResult frame = FrameCodec.ReadFirst(remaining, out long consumed);
            Assert.True(frame.Success);
            remaining = consumed >= remaining.Length
                ? System.Buffers.ReadOnlySequence<byte>.Empty
                : remaining.Slice(consumed);
            Sends.Enqueue(
                new SentFrame(
                    (MessageChannel)(byte)channel,
                    frame.Header.MessageId,
                    frame.Header.Sequence,
                    System.Buffers.BuffersExtensions.ToArray(frame.Payload)));
        }
    }

    public ValueTask CloseAsync(TransportCloseReason reason)
    {
        IsConnected = false;
        _inbound.Writer.TryComplete();
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        IsConnected = false;
        _inbound.Writer.TryComplete();
        return ValueTask.CompletedTask;
    }

    public readonly record struct SentFrame(
        MessageChannel Channel,
        ushort MessageId,
        uint Sequence,
        byte[] Payload);
}

/// <summary>Hands tests a fresh scripted connection per attempt.</summary>
internal sealed class ScriptedConnectionFactory : IClientConnectionFactory
{
    private readonly Queue<FakeClientConnection> _connections = new();

    public FakeClientConnection Enqueue()
    {
        var connection = new FakeClientConnection();
        _connections.Enqueue(connection);
        return connection;
    }

    public ValueTask<IClientConnection> ConnectAsync(CancellationToken ct) =>
        ValueTask.FromResult<IClientConnection>(
            _connections.Count > 0
                ? _connections.Dequeue()
                : throw new InvalidOperationException("No scripted connection remains."));
}
