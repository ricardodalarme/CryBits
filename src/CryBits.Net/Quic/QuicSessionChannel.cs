// System.Net.Quic is annotated with OS platform support even though the transport probes
// QuicListener.IsSupported/QuicConnection.IsSupported at runtime. The guard runs before any call.
#pragma warning disable CA1416

using CryBits.Core.Determinism;
using CryBits.Net.Abstractions;
using CryBits.Net.Channels;
using CryBits.Net.Diagnostics;
using System.Buffers;
using System.Buffers.Binary;
using System.Net;
using System.Net.Quic;
using System.Threading.Channels;

namespace CryBits.Net.Quic;

/// <summary>
/// One established QUIC session with the channel layout defined by the transport contract.
/// </summary>
/// <remarks>
/// <para>
/// Control and Commands share one QUIC connection but each owns a dedicated bidirectional stream, so a
/// command burst cannot delay a control message. Bulk opens one unidirectional stream per transfer and
/// reads it to end. Snapshots would use QUIC datagrams, but <see cref="System.Net.Quic"/> does not expose
/// the datagram API, so a snapshot send is rejected with
/// <see cref="TransportErrorCode.Unsupported"/> rather than silently downgraded to a reliable stream.
/// </para>
/// <para>
/// Each payload written to a Control or Commands stream is prefixed with a four-byte little-endian
/// length. QUIC streams are byte streams; the prefix is what preserves the transport contract's message
/// boundaries. It is a transport concern only: the payload stays an opaque W5-C frame.
/// </para>
/// <para>
/// Before a stream payload is queued, <see cref="QuicFrameChannelPolicy"/> checks that the frame's
/// routing channel matches <see cref="SendOptions.Channel"/>. A mismatch is rejected before any byte is
/// written. The frame channel is a hint only; the protocol layer's <c>MessageChannels.Of(id)</c> remains
/// authoritative. The transport inspects only that routing byte: it never decodes or logs the rest of a
/// payload, and never copies a peer <c>ProtocolRejection.Detail</c> into an error or log line.
/// </para>
/// <para>
/// Outbound queues are bounded per channel and use the configured policy. A full Await queue suspends
/// the sender; a full Reject queue raises <see cref="TransportErrorCode.Backpressure"/>. Inbound queues
/// are bounded too: when one fills, the reader stops pulling from QUIC, and QUIC flow control applies
/// backpressure to the peer instead of buffering without bound.
/// </para>
/// <para>
/// <see cref="System.Net.Quic"/> does not expose MsQuic transport statistics. Bytes and messages are
/// counted at the transport boundary; round-trip time and jitter stay zero rather than being synthesized
/// from a local clock.
/// </para>
/// </remarks>
public sealed class QuicSessionChannel : ISessionChannel
{
    private const int ChannelCount = 4;
    private static readonly ChannelKind[] ChannelOrder =
        [ChannelKind.Control, ChannelKind.Commands, ChannelKind.Bulk, ChannelKind.Snapshots];

    private const int LengthPrefixLength = 4;
    private const int MaxControlFrameLength = QuicFrameChannelPolicy.StreamHeaderLength + (64 * 1024);
    private const int MaxStreamFrameLength = QuicFrameChannelPolicy.StreamHeaderLength + (1024 * 1024);
    private const int BulkReadBufferLength = 16 * 1024;
    private const int CloseTimeoutMilliseconds = 1_000;

    private static int _sessionOrdinal;

    private readonly QuicConnection _connection;
    private readonly QuicTransportOptions _options;
    private readonly bool _isClient;
    private readonly Action<QuicSessionChannel>? _onClosed;
    private readonly Channel<OutboundMessage>[] _outbound;
    private readonly Channel<InboundMessage>[] _inbound;
    private readonly DeliveryMode?[] _channelDelivery = new DeliveryMode?[ChannelCount];
    private readonly SemaphoreSlim _receiveSignal = new(0);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly TaskCompletionSource<bool> _streamsReady =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _streamGate = new();
    private readonly Lock _deliveryGate = new();
    private readonly Lock _metricsGate = new();
    private readonly Lock _closeGate = new();

    private TransportMetricsAccumulator _metrics;
    private QuicStream? _control;
    private QuicStream? _commands;
    private Task? _closeTask;
    private TransportCloseReason _closeReason = TransportCloseReason.Normal;
    private int _receiveCursor;
    private int _closed;
    private int _disposed;

    private QuicSessionChannel(
        QuicConnection connection,
        QuicTransportOptions options,
        bool isClient,
        Action<QuicSessionChannel>? onClosed)
    {
        _connection = connection;
        _options = options;
        _isClient = isClient;
        _onClosed = onClosed;
        Id = NextSessionId();

        _outbound = new Channel<OutboundMessage>[ChannelCount];
        _inbound = new Channel<InboundMessage>[ChannelCount];

        for (var index = 0; index < ChannelCount; index++)
        {
            var channel = ChannelOrder[index];
            var queue = options.For(channel);

            _outbound[index] = Channel.CreateBounded<OutboundMessage>(
                new BoundedChannelOptions(queue.Capacity)
                {
                    FullMode = BoundedChannelFullMode.Wait,
                    SingleReader = true,
                    SingleWriter = false,
                    AllowSynchronousContinuations = false,
                });

            _inbound[index] = Channel.CreateBounded<InboundMessage>(
                new BoundedChannelOptions(queue.Capacity)
                {
                    FullMode = BoundedChannelFullMode.Wait,
                    SingleReader = false,
                    SingleWriter = true,
                    AllowSynchronousContinuations = false,
                });
        }

        _ = AcceptInboundStreamsAsync();
        _ = WriteFramedLoopAsync(ChannelKind.Control);
        _ = WriteFramedLoopAsync(ChannelKind.Commands);
        _ = WriteBulkLoopAsync();
    }

    /// <inheritdoc />
    public SessionId Id { get; }

    /// <summary>The address this endpoint is bound to.</summary>
    public TransportAddress LocalAddress => ToAddress(_connection.LocalEndPoint);

    /// <summary>The address of the peer.</summary>
    public TransportAddress RemoteAddress => ToAddress(_connection.RemoteEndPoint);

    /// <summary>Whether the session has stopped accepting work.</summary>
    public bool IsClosed => Volatile.Read(ref _closed) != 0;

    /// <summary>Whether the platform can carry snapshot datagrams.</summary>
    public bool SupportsDatagrams => QuicTransportCapabilities.SupportsDatagrams;

    /// <inheritdoc />
    public ConnectionMetrics Metrics
    {
        get
        {
            lock (_metricsGate)
            {
                return _metrics.ToMetrics(roundTripMilliseconds: 0, jitterMilliseconds: 0);
            }
        }
    }

    /// <inheritdoc />
    public TransportCloseReason? CloseReason => IsClosed ? _closeReason : null;

    /// <summary>Creates a client session and opens its control and command streams.</summary>
    /// <param name="connection">The connected QUIC connection.</param>
    /// <param name="options">The validated transport options.</param>
    /// <param name="onClosed">Receives the session once when it closes.</param>
    /// <param name="ct">Cancels the stream setup.</param>
    /// <returns>The ready client session.</returns>
    /// <exception cref="TransportException">The control or command stream could not be opened.</exception>
    internal static async ValueTask<QuicSessionChannel> ConnectClientAsync(
        QuicConnection connection,
        QuicTransportOptions options,
        Action<QuicSessionChannel>? onClosed,
        CancellationToken ct)
    {
        var session = new QuicSessionChannel(connection, options, isClient: true, onClosed);
        await session.InitializeClientStreamsAsync(ct).ConfigureAwait(false);
        return session;
    }

    /// <summary>Creates a server session and waits for the client's control and command streams.</summary>
    /// <param name="connection">The accepted QUIC connection.</param>
    /// <param name="options">The validated transport options.</param>
    /// <param name="onClosed">Receives the session once when it closes.</param>
    /// <param name="ct">Cancels the wait.</param>
    /// <returns>The ready server session.</returns>
    /// <exception cref="TransportException">The peer did not open both required streams in time.</exception>
    internal static async ValueTask<QuicSessionChannel> AcceptServerAsync(
        QuicConnection connection,
        QuicTransportOptions options,
        Action<QuicSessionChannel>? onClosed,
        CancellationToken ct)
    {
        var session = new QuicSessionChannel(connection, options, isClient: false, onClosed);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.HandshakeTimeoutSeconds));

        try
        {
            if (!await session.WaitForStreamsReadyAsync(timeout.Token).ConfigureAwait(false))
            {
                await session.CloseAsync(TransportCloseReason.ProtocolError).ConfigureAwait(false);
                throw TransportException.Closed(TransportCloseReason.ProtocolError);
            }
        }
        catch (OperationCanceledException exception)
        {
            await session.CloseAsync(TransportCloseReason.Timeout).ConfigureAwait(false);
            throw new TransportException(
                new TransportError(
                    TransportErrorCode.Timeout,
                    "The peer did not open its control and command streams in time."),
                exception);
        }

        return session;
    }

    /// <inheritdoc />
    public async ValueTask SendAsync(ReadOnlyMemory<byte> payload, SendOptions options, CancellationToken ct)
    {
        EnsureOpen();

        if (!SendOptions.IsDefined(options.Channel))
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.Channel, "The channel is not defined.");
        }

        if (!SendOptions.IsDefined(options.Delivery))
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.Delivery, "The delivery mode is not defined.");
        }

        if (!QuicChannelMap.IsSupported(options.Channel, options.Delivery))
        {
            throw new TransportException(new TransportError(
                TransportErrorCode.Unsupported,
                $"The {options.Channel} channel cannot carry {options.Delivery} over QUIC."));
        }

        if (options.Channel == ChannelKind.Snapshots)
        {
            throw new TransportException(new TransportError(
                TransportErrorCode.Unsupported,
                QuicTransportCapabilities.DatagramsUnavailableReason));
        }

        var frameError = QuicFrameChannelPolicy.Validate(options.Channel, payload);

        if (frameError is not null)
        {
            throw new TransportException(frameError.Value);
        }

        if (_options.FrameValidator is { } protocolValidator)
        {
            TransportError? protocolError;

            try
            {
                protocolError = protocolValidator(options.Channel, payload);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                throw new TransportException(
                    new TransportError(TransportErrorCode.Internal, "The frame validator failed."),
                    exception);
            }

            if (protocolError is not null)
            {
                throw new TransportException(protocolError.Value);
            }
        }

        if (payload.Length > MaxFrameLength(options.Channel))
        {
            throw new TransportException(new TransportError(
                TransportErrorCode.Malformed,
                $"The frame exceeds the {MaxFrameLength(options.Channel)}-byte limit of the {options.Channel} channel."));
        }

        BindDelivery(options.Channel, options.Delivery);

        var message = new OutboundMessage(payload.ToArray(), options.Delivery, TimeSpan.Zero);
        var queue = _outbound[(int)options.Channel];

        try
        {
            if (queue.Writer.TryWrite(message))
            {
                return;
            }

            if (_options.For(options.Channel).Backpressure == BackpressurePolicy.Reject)
            {
                throw TransportException.Backpressure(options.Channel, _options.For(options.Channel).Capacity);
            }

            await queue.Writer.WriteAsync(message, ct).ConfigureAwait(false);
        }
        catch (ChannelClosedException)
        {
            throw TransportException.Closed(CloseReason ?? TransportCloseReason.Normal);
        }
    }

    /// <inheritdoc />
    public async ValueTask<TransportReceiveResult> ReceiveAsync(CancellationToken ct)
    {
        while (true)
        {
            if (TryDequeueInbound(out var result))
            {
                return result;
            }

            if (IsClosed)
            {
                return TransportReceiveResult.Fail(new TransportError(
                    TransportErrorCode.Closed,
                    $"The QUIC session closed. Reason: {_closeReason}."));
            }

            await _receiveSignal.WaitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public ValueTask CloseAsync(TransportCloseReason reason)
    {
        Task closeTask;

        lock (_closeGate)
        {
            _closeTask ??= CloseCoreAsync(reason);
            closeTask = _closeTask;
        }

        return new ValueTask(closeTask);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await CloseAsync(TransportCloseReason.Normal).ConfigureAwait(false);
    }

    private static int MaxFrameLength(ChannelKind channel) =>
        channel == ChannelKind.Control ? MaxControlFrameLength : MaxStreamFrameLength;

    private static SessionId NextSessionId()
    {
        var ordinal = Interlocked.Increment(ref _sessionOrdinal);
        var random = DeterministicRandom.Create(unchecked(((ulong)Environment.ProcessId << 32) ^ (uint)ordinal));

        Span<byte> bytes = stackalloc byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, random.NextUInt64());
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[8..], random.NextUInt64());
        bytes[7] = (byte)((bytes[7] & 0x0F) | 0x40);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);

        return new SessionId(new Guid(bytes));
    }

    private static TransportAddress ToAddress(EndPoint? endPoint) => endPoint switch
    {
        IPEndPoint ip => new TransportAddress(ip.Address.ToString(), ip.Port),
        DnsEndPoint dns => new TransportAddress(dns.Host, dns.Port),
        _ => new TransportAddress(string.Empty, 0),
    };

    private async ValueTask InitializeClientStreamsAsync(CancellationToken ct)
    {
        try
        {
            var control = await _connection.OpenOutboundStreamAsync(QuicStreamType.Bidirectional, ct).ConfigureAwait(false);
            await control.WriteAsync(new byte[] { QuicChannelMap.ControlWireValue }, ct).ConfigureAwait(false);

            var commands = await _connection.OpenOutboundStreamAsync(QuicStreamType.Bidirectional, ct).ConfigureAwait(false);
            await commands.WriteAsync(new byte[] { QuicChannelMap.CommandsWireValue }, ct).ConfigureAwait(false);

            lock (_streamGate)
            {
                _control = control;
                _commands = commands;
            }

            _ = ReadFramesAsync(control, ChannelKind.Control);
            _ = ReadFramesAsync(commands, ChannelKind.Commands);
            _streamsReady.TrySetResult(true);
        }
        catch (Exception exception)
        {
            var failure = QuicErrorMapper.Map(exception);
            await CloseAsync(failure.CloseReason).ConfigureAwait(false);
            throw new TransportException(failure.Error, failure.Cause ?? exception);
        }
    }

    private async Task AcceptInboundStreamsAsync()
    {
        try
        {
            while (!_lifetime.IsCancellationRequested)
            {
                var stream = await _connection.AcceptInboundStreamAsync(_lifetime.Token).ConfigureAwait(false);
                _ = HandleInboundStreamAsync(stream);
            }
        }
        catch (OperationCanceledException)
        {
            // The session is closing.
        }
        catch (ObjectDisposedException)
        {
            // The connection was disposed by a concurrent close.
        }
        catch (Exception exception)
        {
            await FailAsync(exception).ConfigureAwait(false);
        }
    }

    private async Task HandleInboundStreamAsync(QuicStream stream)
    {
        try
        {
            var tag = new byte[1];
            await stream.ReadExactlyAsync(tag, _lifetime.Token).ConfigureAwait(false);

            ChannelKind channel;
            try
            {
                channel = QuicChannelMap.FromWireValue(tag[0]);
            }
            catch (ArgumentOutOfRangeException)
            {
                await RejectStreamAsync(stream).ConfigureAwait(false);
                return;
            }

            if (stream.Type == QuicStreamType.Bidirectional)
            {
                if (_isClient || channel is not (ChannelKind.Control or ChannelKind.Commands))
                {
                    await RejectStreamAsync(stream).ConfigureAwait(false);
                    return;
                }

                QuicStream? existing;

                lock (_streamGate)
                {
                    existing = channel == ChannelKind.Control ? _control : _commands;

                    if (existing is null)
                    {
                        if (channel == ChannelKind.Control)
                        {
                            _control = stream;
                        }
                        else
                        {
                            _commands = stream;
                        }
                    }
                }

                if (existing is not null)
                {
                    await RejectStreamAsync(stream).ConfigureAwait(false);
                    return;
                }

                _ = ReadFramesAsync(stream, channel);
                MaybeSignalStreamsReady();
            }
            else
            {
                if (channel != ChannelKind.Bulk)
                {
                    await RejectStreamAsync(stream).ConfigureAwait(false);
                    return;
                }

                _ = ReadBulkAsync(stream);
            }
        }
        catch (OperationCanceledException)
        {
            await DisposeStreamAsync(stream).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            // The session closed while the stream was being set up.
        }
        catch (Exception exception)
        {
            await FailAsync(exception).ConfigureAwait(false);
        }
    }

    private async Task ReadFramesAsync(QuicStream stream, ChannelKind channel)
    {
        var header = new byte[LengthPrefixLength];

        try
        {
            while (!_lifetime.IsCancellationRequested)
            {
                await stream.ReadExactlyAsync(header, _lifetime.Token).ConfigureAwait(false);
                var length = BinaryPrimitives.ReadUInt32LittleEndian(header);

                if (length > MaxFrameLength(channel))
                {
                    await CloseAsync(TransportCloseReason.ProtocolError).ConfigureAwait(false);
                    return;
                }

                var payload = GC.AllocateUninitializedArray<byte>((int)length);

                if (length > 0)
                {
                    await stream.ReadExactlyAsync(payload, _lifetime.Token).ConfigureAwait(false);
                }

                RecordReceived(payload.Length);
                await WriteInboundAsync(channel, payload, _lifetime.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The session is closing.
        }
        catch (EndOfStreamException exception)
        {
            await FailAsync(exception).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            await FailAsync(exception).ConfigureAwait(false);
        }
    }

    private async Task ReadBulkAsync(QuicStream stream)
    {
        var writer = new ArrayBufferWriter<byte>();
        var buffer = new byte[BulkReadBufferLength];

        try
        {
            while (true)
            {
                var read = await stream.ReadAsync(buffer, _lifetime.Token).ConfigureAwait(false);

                if (read == 0)
                {
                    break;
                }

                if (writer.WrittenCount + read > MaxStreamFrameLength)
                {
                    await CloseAsync(TransportCloseReason.ProtocolError).ConfigureAwait(false);
                    return;
                }

                writer.Write(buffer.AsSpan(0, read));
            }

            var payload = writer.WrittenSpan.ToArray();
            RecordReceived(payload.Length);
            await WriteInboundAsync(ChannelKind.Bulk, payload, _lifetime.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The session is closing.
        }
        catch (Exception exception)
        {
            await FailAsync(exception).ConfigureAwait(false);
        }
        finally
        {
            await DisposeStreamAsync(stream).ConfigureAwait(false);
        }
    }

    private async Task WriteFramedLoopAsync(ChannelKind channel)
    {
        try
        {
            if (!await WaitForStreamsReadyAsync(_lifetime.Token).ConfigureAwait(false))
            {
                return;
            }

            QuicStream stream;

            lock (_streamGate)
            {
                stream = channel == ChannelKind.Control ? _control! : _commands!;
            }

            await foreach (var message in _outbound[(int)channel].Reader.ReadAllAsync(_lifetime.Token).ConfigureAwait(false))
            {
                var frame = GC.AllocateUninitializedArray<byte>(LengthPrefixLength + message.Payload.Length);
                BinaryPrimitives.WriteUInt32LittleEndian(frame, (uint)message.Payload.Length);
                message.Payload.CopyTo(frame.AsSpan(LengthPrefixLength));

                await stream.WriteAsync(frame, _lifetime.Token).ConfigureAwait(false);
                RecordSent(message.Payload.Length);
            }
        }
        catch (OperationCanceledException)
        {
            // The session is closing.
        }
        catch (Exception exception)
        {
            await FailAsync(exception).ConfigureAwait(false);
        }
    }

    private async Task WriteBulkLoopAsync()
    {
        try
        {
            if (!await WaitForStreamsReadyAsync(_lifetime.Token).ConfigureAwait(false))
            {
                return;
            }

            await foreach (var message in _outbound[(int)ChannelKind.Bulk].Reader.ReadAllAsync(_lifetime.Token).ConfigureAwait(false))
            {
                QuicStream? stream = null;

                try
                {
                    stream = await _connection.OpenOutboundStreamAsync(QuicStreamType.Unidirectional, _lifetime.Token)
                        .ConfigureAwait(false);

                    await stream.WriteAsync(new byte[] { QuicChannelMap.BulkWireValue }, _lifetime.Token)
                        .ConfigureAwait(false);
                    await stream.WriteAsync(message.Payload, _lifetime.Token).ConfigureAwait(false);
                    stream.CompleteWrites();
                    RecordSent(message.Payload.Length);
                }
                finally
                {
                    if (stream is not null)
                    {
                        await DisposeStreamAsync(stream).ConfigureAwait(false);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The session is closing.
        }
        catch (Exception exception)
        {
            await FailAsync(exception).ConfigureAwait(false);
        }
    }

    private async ValueTask<bool> WaitForStreamsReadyAsync(CancellationToken ct)
    {
        try
        {
            return await _streamsReady.Task.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private void MaybeSignalStreamsReady()
    {
        if (_isClient)
        {
            return;
        }

        bool ready;

        lock (_streamGate)
        {
            ready = _control is not null && _commands is not null;
        }

        if (ready)
        {
            _streamsReady.TrySetResult(true);
        }
    }

    private async ValueTask WriteInboundAsync(ChannelKind channel, byte[] payload, CancellationToken ct)
    {
        try
        {
            await _inbound[(int)channel].Writer.WriteAsync(new InboundMessage(channel, payload), ct)
                .ConfigureAwait(false);
            _receiveSignal.Release();
        }
        catch (ChannelClosedException)
        {
            // The session closed while the frame was being handed to the application queue.
        }
    }

    private bool TryDequeueInbound(out TransportReceiveResult result)
    {
        for (var offset = 0; offset < ChannelCount; offset++)
        {
            var index = (_receiveCursor + offset) % ChannelCount;

            if (_inbound[index].Reader.TryRead(out var message))
            {
                _receiveCursor = (index + 1) % ChannelCount;
                result = TransportReceiveResult.Ok(message.Channel, message.Payload);
                return true;
            }
        }

        result = default;
        return false;
    }

    private void BindDelivery(ChannelKind channel, DeliveryMode delivery)
    {
        lock (_deliveryGate)
        {
            var slot = (int)channel;
            var bound = _channelDelivery[slot];

            if (bound is not null && bound != delivery)
            {
                throw TransportException.DeliveryModeConflict(channel, bound.Value, delivery);
            }

            _channelDelivery[slot] = delivery;
        }
    }

    private void EnsureOpen()
    {
        if (IsClosed)
        {
            throw TransportException.Closed(_closeReason);
        }
    }

    private void RecordSent(int bytes)
    {
        lock (_metricsGate)
        {
            _metrics.AddSent(bytes);
        }
    }

    private void RecordReceived(int bytes)
    {
        lock (_metricsGate)
        {
            _metrics.AddReceived(bytes);
        }
    }

    private async Task FailAsync(Exception exception)
    {
        if (exception is OperationCanceledException && _lifetime.IsCancellationRequested)
        {
            return;
        }

        if (exception is ObjectDisposedException && IsClosed)
        {
            return;
        }

        var failure = QuicErrorMapper.Map(exception);
        await CloseAsync(failure.CloseReason).ConfigureAwait(false);
    }

    private async ValueTask RejectStreamAsync(QuicStream stream)
    {
        try
        {
            stream.Abort(QuicAbortDirection.Both, QuicErrorMapper.ProtocolErrorCloseCode);
        }
        catch (ObjectDisposedException)
        {
            // The stream is already gone.
        }

        await DisposeStreamAsync(stream).ConfigureAwait(false);
        await CloseAsync(TransportCloseReason.ProtocolError).ConfigureAwait(false);
    }

    private static async ValueTask DisposeStreamAsync(QuicStream stream)
    {
        try
        {
            await stream.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is ObjectDisposedException or QuicException or IOException)
        {
            // A stream that is already gone is still disposed from the transport's point of view.
        }
    }

    private async Task CloseCoreAsync(TransportCloseReason reason)
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0)
        {
            return;
        }

        _closeReason = reason;

        for (var index = 0; index < ChannelCount; index++)
        {
            _outbound[index].Writer.TryComplete();
            _inbound[index].Writer.TryComplete();
        }

        _streamsReady.TrySetResult(false);
        _receiveSignal.Release();
        await _lifetime.CancelAsync().ConfigureAwait(false);

        QuicStream? control;
        QuicStream? commands;

        lock (_streamGate)
        {
            control = _control;
            commands = _commands;
        }

        AbortStream(control, reason);
        AbortStream(commands, reason);

        if (control is not null)
        {
            await DisposeStreamAsync(control).ConfigureAwait(false);
        }

        if (commands is not null)
        {
            await DisposeStreamAsync(commands).ConfigureAwait(false);
        }

        try
        {
            _onClosed?.Invoke(this);
        }
        catch (Exception)
        {
            // A listener callback must never make a close fail.
        }

        try
        {
            using var timeout = new CancellationTokenSource(CloseTimeoutMilliseconds);
            await _connection.CloseAsync(QuicErrorMapper.ToApplicationErrorCode(reason), timeout.Token)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is QuicException or OperationCanceledException or ObjectDisposedException or InvalidOperationException or IOException)
        {
            // A connection that is already gone is still closed from the transport's point of view.
        }

        try
        {
            await _connection.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is ObjectDisposedException or QuicException or IOException)
        {
            // Idempotent disposal.
        }
    }

    private static void AbortStream(QuicStream? stream, TransportCloseReason reason)
    {
        if (stream is null)
        {
            return;
        }

        try
        {
            stream.Abort(QuicAbortDirection.Both, QuicErrorMapper.ToApplicationErrorCode(reason));
        }
        catch (ObjectDisposedException)
        {
            // The stream is already gone.
        }
    }

    /// <summary>One payload waiting in an inbound channel queue.</summary>
    /// <param name="Channel">The channel the payload arrived on.</param>
    /// <param name="Payload">The opaque payload bytes.</param>
    private readonly record struct InboundMessage(ChannelKind Channel, byte[] Payload);
}
