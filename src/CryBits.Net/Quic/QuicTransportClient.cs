// System.Net.Quic is annotated with OS platform support even though the transport probes
// QuicListener.IsSupported/QuicConnection.IsSupported at runtime. The guard runs before any call.
#pragma warning disable CA1416

using CryBits.Net.Abstractions;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Quic;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;

namespace CryBits.Net.Quic;

/// <summary>
/// Opens QUIC sessions with TLS 1.3, the CryBits ALPN, and optional SHA-256 certificate pinning.
/// </summary>
/// <remarks>
/// <para>
/// A client either validates the platform chain or pins the server certificate fingerprint. A pin is an
/// explicit trust decision, so a self-signed server certificate is usable when its SHA-256 digest is
/// configured; without a pin, an untrusted chain is rejected and no partial session is created.
/// </para>
/// <para>
/// The handshake deadline covers the QUIC handshake and the stream setup that follows it. A peer that
/// completes TLS and then stalls before opening the control, command, and snapshot streams is reported
/// as <see cref="TransportErrorCode.Timeout"/>, never as a generic internal failure.
/// </para>
/// <para>
/// <see cref="System.Net.Quic"/> exposes no public round-trip or jitter statistic, so the session
/// reports zero for both. The transport does not synthesize one from a local clock.
/// </para>
/// </remarks>
public sealed class QuicTransportClient : ITransportClient
{
    private readonly QuicTransportOptions _options;
    private readonly ConcurrentDictionary<SessionId, QuicSessionChannel> _sessions = new();
    private readonly Lock _sessionGate = new();
    private int _disposed;

    /// <summary>Creates a client with the requested options.</summary>
    /// <param name="options">The client configuration. It is validated on every connect.</param>
    /// <exception cref="ArgumentException">A client setting is invalid.</exception>
    public QuicTransportClient(QuicTransportOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <summary>The options this client connects with.</summary>
    public QuicTransportOptions Options => _options;

    /// <inheritdoc />
    public async ValueTask<ISessionChannel> ConnectAsync(TransportAddress address, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        _options.ValidateForClient();
        QuicTransportOptions.ValidateConnectAddress(address);

        if (!QuicConnection.IsSupported)
        {
            throw new TransportException(new TransportError(
                TransportErrorCode.Unsupported,
                "QUIC is not supported by this platform or runtime."));
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.HandshakeTimeoutSeconds));

        QuicConnection connection;

        try
        {
            connection = await QuicConnection.ConnectAsync(
                CreateClientOptions(address),
                timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException exception) when (!ct.IsCancellationRequested)
        {
            throw new TransportException(
                new TransportError(TransportErrorCode.Timeout, "The QUIC handshake timed out."),
                exception);
        }
        catch (QuicException exception)
        {
            var failure = QuicErrorMapper.Map(exception);
            throw new TransportException(failure.Error, failure.Cause ?? exception);
        }
        catch (Exception exception) when (exception is AuthenticationException or CryptographicException or IOException)
        {
            var failure = QuicErrorMapper.Map(exception);
            throw new TransportException(failure.Error, failure.Cause ?? exception);
        }

        try
        {
            VerifyNegotiation(connection);

            QuicSessionChannel session;

            try
            {
                // The same deadline covers stream setup: TLS can complete while a peer stalls before
                // opening the streams the session needs.
                session = await QuicSessionChannel.ConnectClientAsync(
                    connection,
                    _options,
                    RemoveSession,
                    timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException exception) when (!ct.IsCancellationRequested)
            {
                throw new TransportException(
                    new TransportError(
                        TransportErrorCode.Timeout,
                        "The QUIC session timed out while opening its control, command, and snapshot streams."),
                    exception);
            }

            if (!TryTrackSession(session))
            {
                await session.CloseAsync(TransportCloseReason.Normal).ConfigureAwait(false);
                throw TransportException.Closed(TransportCloseReason.Normal);
            }

            return session;
        }
        catch
        {
            await DisposeConnectionAsync(connection).ConfigureAwait(false);
            throw;
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        QuicSessionChannel[] sessions;

        lock (_sessionGate)
        {
            sessions = [.. _sessions.Values];
            _sessions.Clear();
        }

        foreach (var session in sessions)
        {
            await session.CloseAsync(TransportCloseReason.Normal).ConfigureAwait(false);
        }
    }

    private QuicClientConnectionOptions CreateClientOptions(TransportAddress address)
    {
        EndPoint remote = IPAddress.TryParse(address.Host, out var ip)
            ? new IPEndPoint(ip, address.Port)
            : new DnsEndPoint(address.Host, address.Port);

        return new QuicClientConnectionOptions
        {
            RemoteEndPoint = remote,
            ClientAuthenticationOptions = new SslClientAuthenticationOptions
            {
                TargetHost = address.Host,
                ApplicationProtocols = [new SslApplicationProtocol(_options.Alpn)],
                EnabledSslProtocols = SslProtocols.Tls13,
                CertificateRevocationCheckMode = System.Security.Cryptography.X509Certificates.X509RevocationMode.NoCheck,
                RemoteCertificateValidationCallback = (_, certificate, _, errors) =>
                    QuicCertificate.IsRemoteCertificateValid(certificate, errors, _options.PinnedServerFingerprint),
            },
            DefaultCloseErrorCode = QuicErrorMapper.NormalCloseCode,
            DefaultStreamErrorCode = QuicErrorMapper.ProtocolErrorCloseCode,
            MaxInboundBidirectionalStreams = _options.MaxBidirectionalStreams,
            MaxInboundUnidirectionalStreams = _options.MaxUnidirectionalStreams,
            IdleTimeout = TimeSpan.FromSeconds(_options.IdleTimeoutSeconds),
            HandshakeTimeout = TimeSpan.FromSeconds(_options.HandshakeTimeoutSeconds),
        };
    }

    private void VerifyNegotiation(QuicConnection connection)
    {
        var expected = new SslApplicationProtocol(_options.Alpn);

        if (connection.NegotiatedApplicationProtocol != expected)
        {
            throw new TransportException(new TransportError(
                TransportErrorCode.Unsupported,
                "The peer did not negotiate the CryBits ALPN."));
        }

        // QUIC is always carried inside TLS 1.3 (RFC 9001); there is no earlier version to fall back to.
        // Any other reported protocol therefore means the negotiation did not complete as required.
        if (connection.SslProtocol != SslProtocols.Tls13)
        {
            throw new TransportException(new TransportError(
                TransportErrorCode.Unsupported,
                "The peer did not negotiate TLS 1.3."));
        }
    }

    /// <summary>
    /// Registers <paramref name="session"/> unless the client is already disposing.
    /// </summary>
    /// <remarks>
    /// The check and the add share one lock with <see cref="DisposeAsync"/>. Without it, a connect that
    /// passed the disposed check could add a session after the dispose snapshot was taken, and that
    /// session would never be closed or removed.
    /// </remarks>
    private bool TryTrackSession(QuicSessionChannel session)
    {
        lock (_sessionGate)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return false;
            }

            _sessions[session.Id] = session;
            return true;
        }
    }

    private void RemoveSession(QuicSessionChannel session)
    {
        lock (_sessionGate)
        {
            _sessions.TryRemove(session.Id, out _);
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
}
