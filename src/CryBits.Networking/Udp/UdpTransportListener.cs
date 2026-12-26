using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Security;

namespace CryBits.Networking.Udp;

/// <summary>
/// Accepts game sessions over UDP through LiteNetLib.
/// </summary>
/// <remarks>
/// <para>
/// A listener bound to a loopback address with <see cref="UdpTransportOptions.AllowLoopbackTrusted"/>
/// enabled admits local loopback peers without a token; that is the only unauthenticated path. Every
/// other session must present a valid single-use connect token and complete the encrypted token
/// handshake before <see cref="AcceptAsync"/> returns it.
/// </para>
/// <para>
/// Pending handshakes are bounded separately from accepted sessions, capped per canonical client
/// address, and time out silently. A bad token receives no reply.
/// </para>
/// </remarks>
public sealed class UdpTransportListener : ITransportListener
{
    private readonly UdpTransportOptions _settings;
    private readonly ConnectTokenAuthority? _authority;
    private readonly ISecureRandomSource _random;
    private readonly TimeProvider _timeProvider;
    private readonly Func<long> _monotonic;
    private readonly UdpHost _host;
    private readonly Channel<ISessionChannel> _accepted;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Lock _pendingGate = new();
    private readonly Dictionary<string, int> _pendingByAddress = new(StringComparer.Ordinal);
    private int _pendingTotal;
    private int _disposed;

    /// <summary>Starts listening. Port 0 picks a free port, reported by <see cref="LocalAddress"/>.</summary>
    /// <param name="address">The IP address or host name to bind, and the port.</param>
    /// <param name="options">The transport settings.</param>
    /// <param name="authority">
    /// The shared connect-token authority, or <see langword="null"/> only when the loopback trusted path
    /// is enabled on a loopback listener.
    /// </param>
    /// <exception cref="ArgumentException">
    /// The loopback trusted path is enabled for a non-loopback listener, or a non-trusted listener has no
    /// token authority.
    /// </exception>
    /// <exception cref="TransportException">The address cannot be bound.</exception>
    public UdpTransportListener(
        TransportAddress address,
        UdpTransportOptions? options = null,
        ConnectTokenAuthority? authority = null)
    {
        _settings = options ?? new UdpTransportOptions();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_settings.MaxPendingSecureHandshakes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_settings.MaxPendingSecureHandshakesPerAddress);
        if (_settings.SecureHandshakeTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "The secure handshake timeout must be positive.");
        }

        bool loopbackHost = IsLoopbackHost(address.Host);
        if (_settings.AllowLoopbackTrusted && !loopbackHost)
        {
            throw new ArgumentException(
                "The loopback trusted path cannot be enabled when the listener binds a non-loopback address.",
                nameof(options));
        }

        if (!_settings.AllowLoopbackTrusted && authority is null)
        {
            throw new ArgumentException(
                "A non-trusted listener requires a connect-token authority.",
                nameof(authority));
        }

        _authority = authority;
        _random = _settings.RandomSource ?? SystemSecureRandomSource.Instance;
        _timeProvider = _settings.TimeProvider;
        _monotonic = _settings.MonotonicMilliseconds ?? MonotonicClock.NowMilliseconds;
        _accepted = Channel.CreateBounded<ISessionChannel>(new BoundedChannelOptions(_settings.MaxSessions)
        {
            SingleReader = true,
            SingleWriter = false,
        });
        _host = new UdpHost(_settings, Queue);

        var ip = IPAddress.TryParse(address.Host, out var parsed) ? parsed : Dns.GetHostAddresses(address.Host)[0];
        var v6 = ip.AddressFamily == AddressFamily.InterNetworkV6;
        _host.Manager.IPv6Enabled = v6;

        if (!_host.Manager.Start(v6 ? IPAddress.Loopback : ip, v6 ? ip : IPAddress.IPv6Loopback, address.Port))
        {
            throw new TransportException(new TransportError(
                TransportErrorCode.Internal,
                $"Could not listen on {address}. Is the port already in use?"));
        }

        LocalAddress = address with { Port = _host.Manager.LocalPort };
    }

    /// <inheritdoc />
    public TransportAddress LocalAddress { get; }

    /// <summary>How many connected sessions the listener holds.</summary>
    public int SessionCount => _host.Sessions.Count();

    /// <summary>How many pending secure handshakes the listener is currently holding.</summary>
    public int PendingHandshakes => Volatile.Read(ref _pendingTotal);

    /// <summary>Returns whether a host name or literal is a loopback address.</summary>
    /// <param name="host">The host name or IP literal.</param>
    /// <returns><see langword="true"/> for a loopback address or <c>localhost</c>.</returns>
    public static bool IsLoopbackHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IPAddress.TryParse(host, out var address) && IsLoopbackAddress(address);
    }

    /// <summary>Returns whether a textual address is loopback.</summary>
    /// <param name="address">The address text, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> for a loopback address.</returns>
    public static bool IsLoopbackAddress(string? address) =>
        IPAddress.TryParse(address, out var parsed) && IsLoopbackAddress(parsed);

    /// <summary>Accepts the next verified session.</summary>
    /// <inheritdoc />
    public async ValueTask<ISessionChannel> AcceptAsync(CancellationToken ct)
    {
        try
        {
            return await _accepted.Reader.ReadAsync(ct).ConfigureAwait(false);
        }
        catch (ChannelClosedException)
        {
            throw TransportException.Closed(TransportCloseReason.ServerShutdown);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _lifetime.CancelAsync().ConfigureAwait(false);
        _accepted.Writer.TryComplete();

        await Task.WhenAll(_host.Sessions
            .Select(session => session.CloseAsync(TransportCloseReason.ServerShutdown).AsTask())).ConfigureAwait(false);

        _host.Manager.Stop();
        _lifetime.Dispose();
    }

    private static bool IsLoopbackAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return IPAddress.IsLoopback(address);
    }

    private void Queue(UdpSession session)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            _ = session.CloseAsync(TransportCloseReason.ServerShutdown).AsTask();
            return;
        }

        if (_settings.AllowLoopbackTrusted && IsLoopbackAddress(session.PeerAddress))
        {
            session.MarkTrustedLoopback();
            EnqueueAccepted(session);
            return;
        }

        if (_authority is null
            || !CanonicalClientAddress.TryParse(session.RemoteAddress, out var sourceAddress)
            || !TryEnterPending(sourceAddress.ToKey()))
        {
            _ = session.CloseAsync(TransportCloseReason.TokenRejected).AsTask();
            return;
        }

        _ = RunHandshakeAsync(session, sourceAddress, sourceAddress.ToKey(), session.RemoteEndPoint);
    }

    private void EnqueueAccepted(ISessionChannel channel)
    {
        if (!_accepted.Writer.TryWrite(channel))
        {
            // Nobody is accepting. Refuse rather than hold sessions without limit.
            _ = channel.CloseAsync(TransportCloseReason.ServerShutdown).AsTask();
        }
    }

    private async Task RunHandshakeAsync(
        UdpSession session,
        CanonicalClientAddress sourceAddress,
        string addressKey,
        string endpointKey)
    {
        try
        {
            using var handshake = new ServerTokenHandshake(_authority!, _random);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            deadline.CancelAfter(_settings.SecureHandshakeTimeout);

            while (!deadline.IsCancellationRequested)
            {
                TransportReceiveResult received;
                try
                {
                    received = await session.ReceiveAsync(deadline.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (!received.Success)
                {
                    break;
                }

                // Nothing before the handshake is larger than a token request.
                if (received.Payload.Length > MaxHandshakeMessage)
                {
                    await session.CloseAsync(TransportCloseReason.SecurityViolation).ConfigureAwait(false);
                    return;
                }

                if (received.Channel != ChannelKind.Control)
                {
                    continue;
                }

                long nowUtcMs = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
                long monotonicMs = _monotonic();
                ReadOnlySpan<byte> payload = received.Payload.Span;

                if (handshake.IsPending && payload.Length == TokenHandshakeRecords.RecordSize)
                {
                    ServerTokenHandshakeStatus responseStatus = handshake.ReceiveResponse(
                        payload,
                        endpointKey,
                        nowUtcMs,
                        monotonicMs,
                        out ServerTokenConnection? connection);
                    switch (responseStatus)
                    {
                        case ServerTokenHandshakeStatus.Accepted when connection is not null:
                            if (PlayerSlotsFull())
                            {
                                connection.Dispose();
                                await session.CloseAsync(TransportCloseReason.ServerShutdown).ConfigureAwait(false);
                                return;
                            }

                            SecureSessionChannel channel = connection.CreateChannel(session);
                            connection.Dispose();
                            EnqueueAccepted(channel);
                            return;
                        case ServerTokenHandshakeStatus.DuplicateResponse:
                        case ServerTokenHandshakeStatus.Ignored:
                            continue;
                        default:
                            await session.CloseAsync(TransportCloseReason.SecurityViolation).ConfigureAwait(false);
                            return;
                    }
                }

                ServerTokenHandshakeStatus requestStatus = handshake.ReceiveRequest(
                    payload,
                    sourceAddress,
                    endpointKey,
                    nowUtcMs,
                    monotonicMs,
                    out byte[]? challenge);
                switch (requestStatus)
                {
                    case ServerTokenHandshakeStatus.ChallengeSent:
                    case ServerTokenHandshakeStatus.RetransmitChallenge:
                        try
                        {
                            await session.SendAsync(
                                    challenge!,
                                    new SendOptions(ChannelKind.Control, DeliveryMode.ReliableOrdered),
                                    deadline.Token)
                                .ConfigureAwait(false);
                        }
                        catch (Exception exception) when (exception is TransportException or OperationCanceledException)
                        {
                            break;
                        }

                        continue;
                    case ServerTokenHandshakeStatus.Ignored:
                        continue;
                    default:
                        await session.CloseAsync(TransportCloseReason.SecurityViolation).ConfigureAwait(false);
                        return;
                }
            }

            if (session.CloseReason is null)
            {
                await session.CloseAsync(TransportCloseReason.TokenRejected).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            await session.CloseAsync(TransportCloseReason.SecurityViolation).ConfigureAwait(false);
        }
        finally
        {
            ExitPending(addressKey);
        }
    }

    private static readonly int MaxHandshakeMessage =
        Math.Max(TokenHandshakeRecords.RecordSize, ConnectTokenCodec.IpV6TokenSize + 8);

    // The session asking is still counted as pending, so it is not one of the players counted here.
    private bool PlayerSlotsFull() =>
        _host.Sessions.Count(static session => session.CloseReason is null) - PendingHandshakes >= _settings.MaxSessions;

    private bool TryEnterPending(string addressKey)
    {
        lock (_pendingGate)
        {
            if (_pendingTotal >= _settings.PendingLimit)
            {
                return false;
            }

            _pendingByAddress.TryGetValue(addressKey, out int count);
            if (count >= _settings.MaxPendingSecureHandshakesPerAddress)
            {
                return false;
            }

            _pendingTotal++;
            _pendingByAddress[addressKey] = count + 1;
            return true;
        }
    }

    private void ExitPending(string addressKey)
    {
        lock (_pendingGate)
        {
            _pendingTotal = Math.Max(0, _pendingTotal - 1);
            if (_pendingByAddress.TryGetValue(addressKey, out int count))
            {
                if (count <= 1)
                {
                    _pendingByAddress.Remove(addressKey);
                }
                else
                {
                    _pendingByAddress[addressKey] = count - 1;
                }
            }
        }
    }
}
