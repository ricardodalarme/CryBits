using System.Buffers;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;

namespace CryBits.Client.Connection;

/// <summary>
/// One framed message received from the server.
/// </summary>
/// <param name="TransportChannel">The transport channel the payload arrived on.</param>
/// <param name="MessageId">The stable schema message id, or zero for an unframed snapshot payload.</param>
/// <param name="Channel">The declared channel of the message.</param>
/// <param name="Sequence">The sender's per-channel frame sequence, or zero for an unframed payload.</param>
/// <param name="Payload">A private copy of the payload.</param>
public readonly record struct ClientInboundFrame(
    ChannelKind TransportChannel,
    ushort MessageId,
    MessageChannel Channel,
    uint Sequence,
    ReadOnlyMemory<byte> Payload);

/// <summary>
/// The outcome of one receive attempt.
/// </summary>
/// <param name="Success">Whether a frame arrived.</param>
/// <param name="Frame">The frame, when <paramref name="Success"/> is set.</param>
/// <param name="Error">A human-readable failure, or <see langword="null"/> on success.</param>
public readonly record struct ClientReceiveResult(
    bool Success,
    ClientInboundFrame Frame,
    string? Error)
{
    /// <summary>Creates a successful receive.</summary>
    /// <param name="frame">The frame.</param>
    /// <returns>The result.</returns>
    public static ClientReceiveResult Ok(ClientInboundFrame frame) => new(true, frame, null);

    /// <summary>Creates a failed receive.</summary>
    /// <param name="error">The failure detail.</param>
    /// <returns>The result.</returns>
    public static ClientReceiveResult Fail(string error) => new(false, default, error);
}

/// <summary>
/// The framed connection the client host drives.
/// </summary>
/// <remarks>
/// <para>
/// The seam keeps the transport and framing out of the session flow: the host sends a declared message by
/// id and payload, receives a decoded frame, and never sees a channel queue, a stream, or a socket. A UDP
/// implementation and the offline loopback implementation differ only in the transport they wrap.
/// </para>
/// <para>
/// Every send is reliable and ordered. A receive failure is a value, not an exception, because a closed
/// session is an expected end-of-stream that the session state machine must observe.
/// </para>
/// </remarks>
public interface IClientConnection : IAsyncDisposable
{
    /// <summary>Returns whether the underlying transport session is open.</summary>
    bool IsConnected { get; }

    /// <summary>The session identity the transport minted, for diagnostics.</summary>
    Guid TransportSessionId { get; }

    /// <summary>Waits for one framed message.</summary>
    /// <param name="ct">Cancels the wait.</param>
    /// <returns>The frame or a failure.</returns>
    ValueTask<ClientReceiveResult> ReceiveAsync(CancellationToken ct);

    /// <summary>Sends one control message.</summary>
    /// <param name="messageId">The stable schema message id.</param>
    /// <param name="payload">The encoded payload; the transport copies it.</param>
    /// <param name="ct">Cancels the send.</param>
    /// <returns>A task that completes when the frame is queued.</returns>
    ValueTask SendControlAsync(ushort messageId, ReadOnlyMemory<byte> payload, CancellationToken ct);

    /// <summary>Sends one gameplay command.</summary>
    /// <param name="messageId">The stable schema message id.</param>
    /// <param name="payload">The encoded payload; the transport copies it.</param>
    /// <param name="ct">Cancels the send.</param>
    /// <returns>A task that completes when the frame is queued.</returns>
    ValueTask SendCommandAsync(ushort messageId, ReadOnlyMemory<byte> payload, CancellationToken ct);

    /// <summary>Sends one bulk payload, such as a content request.</summary>
    /// <param name="messageId">The stable schema message id.</param>
    /// <param name="payload">The encoded payload; the transport copies it.</param>
    /// <param name="ct">Cancels the send.</param>
    /// <returns>A task that completes when the frame is queued.</returns>
    ValueTask SendBulkAsync(ushort messageId, ReadOnlyMemory<byte> payload, CancellationToken ct);

    /// <summary>Sends an already-framed payload.</summary>
    /// <param name="channel">The transport channel.</param>
    /// <param name="framedPayload">The complete W5-C frame.</param>
    /// <param name="ct">Cancels the send.</param>
    /// <returns>A task that completes when the frame is queued.</returns>
    /// <remarks>
    /// A command encoder produced by <c>ClientCommandEncoder</c> already writes a complete frame with the
    /// declared id, channel, and sequence. Re-framing it would double the header, so the host uses this
    /// member for encoded commands and the message-level members for payloads it encodes itself.
    /// </remarks>
    ValueTask SendFramedAsync(ChannelKind channel, ReadOnlyMemory<byte> framedPayload, CancellationToken ct);

    /// <summary>Closes the session.</summary>
    /// <param name="reason">Why the client closes.</param>
    /// <returns>A task that completes when the transport is closed.</returns>
    /// <remarks>Closing twice is a no-op, so a shutdown path may call it unconditionally.</remarks>
    ValueTask CloseAsync(TransportCloseReason reason);
}

/// <summary>
/// Opens client connections.
/// </summary>
/// <remarks>
/// The factory is the one place that knows whether the client speaks UDP or loopback. Nothing above it
/// branches on offline mode: the host composes a different factory and the session flow is identical.
/// </remarks>
public interface IClientConnectionFactory
{
    /// <summary>Opens a connection.</summary>
    /// <param name="ct">Cancels the connect.</param>
    /// <returns>The connected session.</returns>
    ValueTask<IClientConnection> ConnectAsync(CancellationToken ct);

    /// <summary>Opens a secure connection with a connect token from the login endpoint.</summary>
    /// <param name="credential">The single-use token and its root keys.</param>
    /// <param name="ct">Cancels the connect and token handshake.</param>
    /// <returns>The connected encrypted session.</returns>
    /// <remarks>
    /// The default implementation ignores the credential and calls <see cref="ConnectAsync(CancellationToken)"/>,
    /// which is what an in-memory scripted connection in a test does.
    /// </remarks>
    ValueTask<IClientConnection> ConnectAsync(ConnectTokenCredential credential, CancellationToken ct) =>
        ConnectAsync(ct);
}

/// <summary>
/// A <see cref="IClientConnection"/> over a CryBits transport session with W5-C framing.
/// </summary>
/// <remarks>
/// Each send writes one stream frame with the declared message id and channel and increments a per-channel
/// sequence. Each receive validates the frame and copies the payload, so a transport buffer can be reused
/// immediately.
/// </remarks>
public sealed class TransportClientConnection : IClientConnection
{
    private readonly ISessionChannel _channel;
    private readonly uint[] _sequences = new uint[4];
    private int _closed;

    /// <summary>Creates the connection over an established session.</summary>
    /// <param name="channel">The transport session.</param>
    /// <exception cref="ArgumentNullException"><paramref name="channel"/> is <see langword="null"/>.</exception>
    public TransportClientConnection(ISessionChannel channel)
    {
        _channel = channel ?? throw new ArgumentNullException(nameof(channel));
    }

    /// <inheritdoc />
    public bool IsConnected => Volatile.Read(ref _closed) == 0 && _channel.CloseReason is null;

    /// <inheritdoc />
    public Guid TransportSessionId => _channel.Id.Value;

    /// <inheritdoc />
    public async ValueTask<ClientReceiveResult> ReceiveAsync(CancellationToken ct)
    {
        TransportReceiveResult received;
        try
        {
            received = await _channel.ReceiveAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return ClientReceiveResult.Fail(exception.Message);
        }

        if (!received.Success)
        {
            return ClientReceiveResult.Fail(received.Error?.Code.ToString() ?? "transport closed");
        }

        // Steady-state snapshots are state, not messages: the server writes the W5-D payload directly on
        // the snapshot channel without a W5-C frame. The session layer decodes it as a snapshot or a
        // fragment; framing it here would misread the snapshot header as a frame header.
        if (received.Channel == ChannelKind.Snapshots)
        {
            return ClientReceiveResult.Ok(
                new ClientInboundFrame(
                    ChannelKind.Snapshots,
                    MessageId: 0,
                    MessageChannel.Snapshots,
                    Sequence: 0,
                    received.Payload.ToArray()));
        }

        FrameReadResult frame = FrameCodec.Read(new ReadOnlySequence<byte>(received.Payload));
        if (!frame.Success)
        {
            return ClientReceiveResult.Fail(frame.Error?.Code.ToString() ?? "invalid frame");
        }

        FrameHeader header = frame.Header;
        MessageChannel channel;
        if (MessageChannels.TryGet(header.MessageId, out MessageChannel declared))
        {
            channel = declared;
        }
        else
        {
            channel = header.Channel;
        }

        return ClientReceiveResult.Ok(
            new ClientInboundFrame(
                received.Channel,
                header.MessageId,
                channel,
                header.Sequence,
                frame.Payload.IsEmpty
                    ? ReadOnlyMemory<byte>.Empty
                    : frame.Payload.IsSingleSegment ? frame.Payload.First : frame.Payload.ToArray()));
    }

    /// <inheritdoc />
    public ValueTask SendControlAsync(ushort messageId, ReadOnlyMemory<byte> payload, CancellationToken ct) =>
        SendAsync(messageId, MessageChannel.Control, payload, ct);

    /// <inheritdoc />
    public ValueTask SendCommandAsync(ushort messageId, ReadOnlyMemory<byte> payload, CancellationToken ct) =>
        SendAsync(messageId, MessageChannel.Commands, payload, ct);

    /// <inheritdoc />
    public ValueTask SendBulkAsync(ushort messageId, ReadOnlyMemory<byte> payload, CancellationToken ct) =>
        SendAsync(messageId, MessageChannel.Bulk, payload, ct);

    /// <inheritdoc />
    public ValueTask SendFramedAsync(
        ChannelKind channel,
        ReadOnlyMemory<byte> framedPayload,
        CancellationToken ct)
    {
        if (!IsConnected)
        {
            throw new InvalidOperationException("The client connection is closed.");
        }

        return _channel.SendAsync(
            framedPayload,
            new SendOptions(channel, channel == ChannelKind.Movement ? DeliveryMode.UnreliableSequenced : DeliveryMode.ReliableOrdered),
            ct);
    }

    /// <inheritdoc />
    public async ValueTask CloseAsync(TransportCloseReason reason)
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0)
        {
            return;
        }

        await _channel.CloseAsync(reason).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0)
        {
            return;
        }

        await _channel.DisposeAsync().ConfigureAwait(false);
    }

    private ValueTask SendAsync(
        ushort messageId,
        MessageChannel channel,
        ReadOnlyMemory<byte> payload,
        CancellationToken ct)
    {
        if (!IsConnected)
        {
            throw new InvalidOperationException("The client connection is closed.");
        }

        var writer = new ArrayBufferWriter<byte>(FrameCodec.StreamHeaderLength + payload.Length);
        uint sequence = unchecked((uint)Interlocked.Increment(ref _sequences[(int)channel]) - 1);
        FrameCodec.Write(
            writer,
            FrameCodec.CreateHeader(messageId, FrameFlags.None, channel, sequence, payload.Span),
            payload.Span);

        return _channel.SendAsync(
            writer.WrittenMemory,
            new SendOptions((ChannelKind)(byte)channel, DeliveryMode.ReliableOrdered),
            ct);
    }
}
