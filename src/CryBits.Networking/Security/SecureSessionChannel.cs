using System.Security.Cryptography;
using CryBits.Networking.Abstractions;

namespace CryBits.Networking.Security;

/// <summary>
/// An authenticated, encrypted view over an established transport session.
/// </summary>
/// <remarks>
/// <para>
/// Every payload is encrypted before it reaches the inner session and authenticated before it is
/// returned. One shared send state and sequence counter covers every <see cref="ChannelKind"/>: the
/// channel travels only in the associated data, so a concurrent send on another channel can never reuse
/// a sequence or nonce. Sequence reservation and the frame, byte and key-age limits are checked under
/// one lock before encryption.
/// </para>
/// <para>
/// Receive checks the envelope shape and replay window before decrypting, and advances the window only
/// after the tag verifies. Invalid packets are dropped without a reply; 16 failures inside 10 seconds
/// close the session. Keys are zeroed when the channel closes or is disposed.
/// </para>
/// </remarks>
public sealed class SecureSessionChannel : ISessionChannel
{
    private readonly ISessionChannel _inner;
    private readonly SecureChannelOptions _options;
    private readonly Func<long> _monotonic;
    private readonly long _startedMs;
    private readonly Lock _sendGate = new();
    private readonly Lock _receiveGate = new();
    private readonly SecurePayloadCipher _sendCipher;
    private readonly SecurePayloadCipher _receiveCipher;

    // One window per channel: a slow reliable channel must not fall out of the window of a fast one.
    private readonly ReplayWindow[] _windows =
    [
        .. Enum.GetValues<ChannelKind>().Select(static _ => new ReplayWindow()),
    ];
    private readonly Queue<long> _failures = new();

    private ulong _nextSequence;
    private long _framesReserved;
    private long _bytesReserved;
    private int _closeReason = -1;
    private int _secretsZeroed;
    private bool _disposed;

    /// <summary>Creates an encrypted session over <paramref name="inner"/>.</summary>
    /// <param name="inner">The transport session that carries envelopes.</param>
    /// <param name="sendKey">The 32-byte key for outgoing payloads.</param>
    /// <param name="receiveKey">The 32-byte key for incoming payloads.</param>
    /// <param name="claims">The verified token claims for a server session, or <see langword="null"/>.</param>
    /// <param name="options">Limits and clock overrides, or <see langword="null"/> for the defaults.</param>
    /// <exception cref="ArgumentNullException"><paramref name="inner"/> is <see langword="null"/>.</exception>
    public SecureSessionChannel(
        ISessionChannel inner,
        ReadOnlySpan<byte> sendKey,
        ReadOnlySpan<byte> receiveKey,
        SecureSessionClaims? claims = null,
        SecureChannelOptions? options = null
    )
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _options = options ?? new SecureChannelOptions();
        _options.Validate();
        _monotonic = _options.MonotonicMilliseconds ?? MonotonicClock.NowMilliseconds;
        _startedMs = _options.StartMonotonicMilliseconds ?? _monotonic();
        _sendCipher = new SecurePayloadCipher(sendKey);
        _receiveCipher = new SecurePayloadCipher(receiveKey);
        SecureClaims = claims;
    }

    /// <inheritdoc />
    public SessionId Id => _inner.Id;

    /// <inheritdoc />
    public TransportCapabilities Capabilities => _inner.Capabilities;

    /// <inheritdoc />
    public string? RemoteAddress => _inner.RemoteAddress;

    /// <inheritdoc />
    public ConnectionMetrics Metrics => _inner.Metrics;

    /// <inheritdoc />
    public TransportCloseReason? CloseReason
    {
        get
        {
            var reason = Volatile.Read(ref _closeReason);
            return reason >= 0 ? (TransportCloseReason)reason : _inner.CloseReason;
        }
    }

    /// <inheritdoc />
    public SecureSessionClaims? SecureClaims { get; }

    /// <inheritdoc />
    public bool IsTrustedLoopback => false;

    /// <summary>The next sequence this direction will reserve, for diagnostics.</summary>
    public ulong NextSendSequence
    {
        get
        {
            lock (_sendGate)
            {
                return _nextSequence;
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask SendAsync(ReadOnlyMemory<byte> payload, SendOptions options, CancellationToken ct)
    {
        if (!SendOptions.IsDefined(options.Channel))
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.Channel, "The channel is not defined.");
        }

        if (!SendOptions.IsDefined(options.Delivery))
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.Delivery,
                "The delivery mode is not defined."
            );
        }

        ct.ThrowIfCancellationRequested();
        var envelope = new byte[payload.Length + SecurePayloadCipher.Overhead];

        lock (_sendGate)
        {
            EnsureOpen();
            var now = _monotonic();
            if (
                now - _startedMs >= (long)_options.KeyAgeLimit.TotalMilliseconds
                || _framesReserved + 1 >= _options.FrameLimit
                || _bytesReserved + payload.Length >= _options.ByteLimit
                || _nextSequence == ulong.MaxValue
            )
            {
                CloseCore(TransportCloseReason.KeyLimit);
                throw TransportException.Closed(TransportCloseReason.KeyLimit);
            }

            var sequence = _nextSequence;
            _nextSequence++;
            _framesReserved++;
            _bytesReserved += payload.Length;
            try
            {
                _sendCipher.Seal(sequence, options.Channel, payload.Span, envelope);
            }
            catch (ObjectDisposedException)
            {
                throw TransportException.Closed(CloseReason ?? TransportCloseReason.KeyLimit);
            }
        }

        await _inner.SendAsync(envelope, options, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<TransportReceiveResult> ReceiveAsync(CancellationToken ct)
    {
        while (true)
        {
            var received = await _inner.ReceiveAsync(ct).ConfigureAwait(false);
            if (!received.Success)
            {
                return received;
            }

            var envelope = received.Payload.Span;
            if (
                !SecurePayloadCipher.TryReadSequence(envelope, out var sequence)
                || !SendOptions.IsDefined(received.Channel)
            )
            {
                if (RecordAuthenticationFailure())
                {
                    return ClosedResult();
                }

                continue;
            }

            var plaintext = new byte[envelope.Length - SecurePayloadCipher.Overhead];
            bool replay;
            bool opened;
            lock (_receiveGate)
            {
                // Another thread can close the session while the transport receive is pending, and closing
                // disposes the cipher under this lock.
                if (Volatile.Read(ref _secretsZeroed) != 0)
                {
                    return ClosedResult();
                }

                var window = _windows[(int)received.Channel];
                replay = !window.CanAccept(sequence);
                opened = !replay && _receiveCipher.TryOpen(sequence, received.Channel, envelope, plaintext);
                if (opened)
                {
                    window.Commit(sequence);
                }
            }

            if (replay)
            {
                continue;
            }

            if (!opened)
            {
                CryptographicOperations.ZeroMemory(plaintext);
                if (RecordAuthenticationFailure())
                {
                    return ClosedResult();
                }

                continue;
            }

            return TransportReceiveResult.Ok(received.Channel, plaintext);
        }
    }

    /// <inheritdoc />
    public async ValueTask CloseAsync(TransportCloseReason reason)
    {
        CloseCore(reason);
        await _inner.CloseAsync(reason).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CloseCore(TransportCloseReason.Normal);
        await _inner.DisposeAsync().ConfigureAwait(false);
    }

    private bool RecordAuthenticationFailure()
    {
        var now = _monotonic();
        var window = (long)_options.AuthenticationFailureWindow.TotalMilliseconds;
        lock (_receiveGate)
        {
            _failures.Enqueue(now);
            while (_failures.Count > 0 && now - _failures.Peek() >= window)
            {
                _failures.Dequeue();
            }

            if (_failures.Count >= _options.MaxAuthenticationFailures)
            {
                CloseCore(TransportCloseReason.SecurityViolation);
                return true;
            }
        }

        return false;
    }

    private TransportReceiveResult ClosedResult() =>
        TransportReceiveResult.Fail(
            new TransportError(TransportErrorCode.Closed, $"The secure session closed: {CloseReason}.")
        );

    private void EnsureOpen()
    {
        if (_disposed || Volatile.Read(ref _closeReason) >= 0 || _inner.CloseReason is not null)
        {
            throw TransportException.Closed(CloseReason ?? TransportCloseReason.ProtocolError);
        }
    }

    private void CloseCore(TransportCloseReason reason)
    {
        Interlocked.CompareExchange(ref _closeReason, (int)reason, -1);
        if (Interlocked.Exchange(ref _secretsZeroed, 1) != 0)
        {
            return;
        }

        lock (_receiveGate)
        {
            foreach (var window in _windows)
            {
                window.Reset();
            }

            _receiveCipher.Dispose();
        }

        lock (_sendGate)
        {
            _sendCipher.Dispose();
        }

        if (_inner.CloseReason is null && reason is not TransportCloseReason.Normal)
        {
            _ = _inner
                .CloseAsync(reason)
                .AsTask()
                .ContinueWith(static task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
        }
    }
}
