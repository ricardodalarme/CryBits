// System.Net.Quic is annotated with OS platform support even though the transport probes
// QuicListener.IsSupported/QuicConnection.IsSupported at runtime. The guard runs before any call.
#pragma warning disable CA1416

using CryBits.Net.Abstractions;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Quic;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace CryBits.Net.Quic;

/// <summary>
/// Accepts inbound QUIC sessions with TLS 1.3, a configured certificate, and the CryBits ALPN.
/// </summary>
/// <remarks>
/// <para>
/// The listener validates its options and loads its certificate before it binds, so a configuration
/// error fails startup instead of the first connection. The certificate password, private key, and
/// certificate path never appear in an exception or log message.
/// </para>
/// <para>
/// Disposal is a graceful shutdown: the listener stops accepting, waits a bounded time for established
/// sessions to close, then closes the survivors with <see cref="TransportCloseReason.ServerShutdown"/>.
/// </para>
/// </remarks>
public sealed class QuicTransportListener : ITransportListener
{
    private readonly QuicListener _listener;
    private readonly QuicTransportOptions _options;
    private readonly X509Certificate2 _certificate;
    private readonly ConcurrentDictionary<SessionId, QuicSessionChannel> _sessions = new();
    private readonly ConcurrentQueue<QuicSessionChannel> _accepted = new();
    private readonly SemaphoreSlim _acceptSignal = new(0);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Lock _drainGate = new();

    private TaskCompletionSource? _drained;
    private int _stopping;
    private int _disposed;

    private QuicTransportListener(QuicListener listener, QuicTransportOptions options, X509Certificate2 certificate)
    {
        _listener = listener;
        _options = options;
        _certificate = certificate;
        LocalAddress = ToAddress(listener.LocalEndPoint);
        _ = AcceptLoopAsync();
    }

    /// <inheritdoc />
    /// <remarks>
    /// This is the endpoint the platform actually bound, reported as a literal address and the real
    /// port. With an ephemeral port, or a wildcard or <c>localhost</c> listen host, the configured string
    /// is not what a client has to dial, so it is never echoed here.
    /// </remarks>
    public TransportAddress LocalAddress { get; }

    /// <summary>Starts a listener with the requested options.</summary>
    /// <param name="options">The listener configuration. It is validated before binding.</param>
    /// <param name="ct">Cancels the bind.</param>
    /// <returns>A bound listener ready to accept sessions.</returns>
    /// <exception cref="TransportException">
    /// QUIC is not supported, the certificate cannot be loaded, or the socket cannot bind.
    /// </exception>
    public static async ValueTask<QuicTransportListener> ListenAsync(
        QuicTransportOptions options,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.ValidateForListener();

        if (!QuicListener.IsSupported)
        {
            throw new TransportException(new TransportError(
                TransportErrorCode.Unsupported,
                "QUIC is not supported by this platform or runtime."));
        }

        var certificate = QuicCertificate.LoadServerCertificate(options);

        try
        {
            var listener = await QuicListener.ListenAsync(
                new QuicListenerOptions
                {
                    ListenEndPoint = ResolveEndPoint(options),
                    ListenBacklog = 16,
                    ApplicationProtocols = [new SslApplicationProtocol(options.Alpn)],
                    ConnectionOptionsCallback = (_, _, _) =>
                        ValueTask.FromResult(CreateServerOptions(options, certificate)),
                },
                ct).ConfigureAwait(false);

            return new QuicTransportListener(listener, options, certificate);
        }
        catch (OperationCanceledException)
        {
            certificate.Dispose();
            throw;
        }
        catch (QuicException exception)
        {
            certificate.Dispose();
            var failure = QuicErrorMapper.Map(exception);
            throw new TransportException(failure.Error, failure.Cause ?? exception);
        }
        catch (Exception exception) when (exception is SocketException or IOException or CryptographicException)
        {
            certificate.Dispose();
            throw new TransportException(
                new TransportError(TransportErrorCode.Unsupported, "The QUIC listener could not bind."),
                exception);
        }
    }

    /// <inheritdoc />
    public async ValueTask<ISessionChannel> AcceptAsync(CancellationToken ct)
    {
        while (true)
        {
            if (Volatile.Read(ref _stopping) != 0)
            {
                throw TransportException.Closed(TransportCloseReason.ServerShutdown);
            }

            if (_accepted.TryDequeue(out var session))
            {
                return session;
            }

            await _acceptSignal.WaitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>Stops accepting and drains established sessions for a bounded time.</summary>
    /// <param name="drainTimeout">How long to wait for sessions to close themselves before forcing them.</param>
    /// <returns>A task that completes once the listener and its sessions are closed.</returns>
    public async ValueTask ShutdownAsync(TimeSpan drainTimeout)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(drainTimeout, TimeSpan.Zero);

        if (Interlocked.Exchange(ref _stopping, 1) != 0)
        {
            return;
        }

        _acceptSignal.Release();
        await _lifetime.CancelAsync().ConfigureAwait(false);

        try
        {
            await _listener.DisposeAsync().ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            // The listener is already gone.
        }

        Task drained;
        TaskCompletionSource completion;

        lock (_drainGate)
        {
            completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _drained = completion;

            if (_sessions.IsEmpty)
            {
                completion.TrySetResult();
            }

            drained = completion.Task;
        }

        if (drainTimeout > TimeSpan.Zero)
        {
            using var timeout = new CancellationTokenSource(drainTimeout);

            try
            {
                await drained.WaitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The bounded drain expired; close what is left below.
            }
        }

        foreach (var session in _sessions.Values)
        {
            await session.CloseAsync(TransportCloseReason.ServerShutdown).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await ShutdownAsync(TimeSpan.FromSeconds(_options.ShutdownDrainSeconds)).ConfigureAwait(false);
        _certificate.Dispose();
    }

    private static IPEndPoint ResolveEndPoint(QuicTransportOptions options) => options.ListenHost switch
    {
        "*" or "+" or "0.0.0.0" => new IPEndPoint(IPAddress.Any, options.ListenPort),
        "::" => new IPEndPoint(IPAddress.IPv6Any, options.ListenPort),
        "localhost" => new IPEndPoint(IPAddress.Loopback, options.ListenPort),
        _ when IPAddress.TryParse(options.ListenHost, out var address) => new IPEndPoint(address, options.ListenPort),
        _ => throw new ArgumentException("The listen host is not a literal address.", nameof(options)),
    };

    private static TransportAddress ToAddress(EndPoint endPoint) => endPoint switch
    {
        IPEndPoint ip => new TransportAddress(ip.Address.ToString(), ip.Port),
        DnsEndPoint dns => new TransportAddress(dns.Host, dns.Port),
        _ => new TransportAddress(string.Empty, 0),
    };

    private static QuicServerConnectionOptions CreateServerOptions(
        QuicTransportOptions options,
        X509Certificate2 certificate) =>
        new()
        {
            ServerAuthenticationOptions = new SslServerAuthenticationOptions
            {
                ServerCertificate = certificate,
                ApplicationProtocols = [new SslApplicationProtocol(options.Alpn)],
                EnabledSslProtocols = SslProtocols.Tls13,
                ClientCertificateRequired = false,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
            },
            DefaultCloseErrorCode = QuicErrorMapper.NormalCloseCode,
            DefaultStreamErrorCode = QuicErrorMapper.ProtocolErrorCloseCode,
            MaxInboundBidirectionalStreams = options.MaxBidirectionalStreams,
            MaxInboundUnidirectionalStreams = options.MaxUnidirectionalStreams,
            IdleTimeout = TimeSpan.FromSeconds(options.IdleTimeoutSeconds),
            HandshakeTimeout = TimeSpan.FromSeconds(options.HandshakeTimeoutSeconds),
        };

    private async Task AcceptLoopAsync()
    {
        try
        {
            while (!_lifetime.IsCancellationRequested)
            {
                QuicConnection connection;

                try
                {
                    connection = await _listener.AcceptConnectionAsync(_lifetime.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (QuicException)
                {
                    if (Volatile.Read(ref _stopping) != 0)
                    {
                        return;
                    }

                    continue;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    if (Volatile.Read(ref _stopping) != 0)
                    {
                        return;
                    }

                    continue;
                }

                _ = TrackConnectionAsync(connection);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The listener is already stopping or broken; AcceptAsync observes the stopping flag.
        }
    }

    private async Task TrackConnectionAsync(QuicConnection connection)
    {
        try
        {
            var session = await QuicSessionChannel.AcceptServerAsync(
                connection,
                _options,
                RemoveSession,
                _lifetime.Token).ConfigureAwait(false);

            if (Volatile.Read(ref _stopping) != 0)
            {
                await session.CloseAsync(TransportCloseReason.ServerShutdown).ConfigureAwait(false);
                return;
            }

            _sessions[session.Id] = session;
            _accepted.Enqueue(session);
            _acceptSignal.Release();
        }
        catch (OperationCanceledException)
        {
            await DisposeConnectionAsync(connection).ConfigureAwait(false);
        }
        catch (TransportException)
        {
            await DisposeConnectionAsync(connection).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is QuicException or IOException or AuthenticationException)
        {
            await DisposeConnectionAsync(connection).ConfigureAwait(false);
        }
        catch (Exception)
        {
            await DisposeConnectionAsync(connection).ConfigureAwait(false);
        }
    }

    private static async ValueTask DisposeConnectionAsync(QuicConnection connection)
    {
        try
        {
            using var timeout = new CancellationTokenSource(1_000);
            await connection.CloseAsync(QuicErrorMapper.ProtocolErrorCloseCode, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is QuicException or OperationCanceledException or ObjectDisposedException or InvalidOperationException or IOException)
        {
            // The connection is already closed.
        }

        try
        {
            await connection.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is ObjectDisposedException or QuicException or IOException)
        {
            // Idempotent disposal.
        }
    }

    private void RemoveSession(QuicSessionChannel session)
    {
        _sessions.TryRemove(session.Id, out _);

        lock (_drainGate)
        {
            if (_sessions.IsEmpty)
            {
                _drained?.TrySetResult();
            }
        }
    }
}
