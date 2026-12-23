using System.Net;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Security;

namespace CryBits.Networking.Udp;

/// <summary>Opens game sessions over UDP through LiteNetLib.</summary>
public sealed class UdpTransportClient : ITransportClient
{
    private readonly UdpTransportOptions _options;
    private readonly List<UdpSession> _sessions = [];
    private bool _disposed;

    /// <summary>Creates a client.</summary>
    /// <param name="options">The transport settings.</param>
    public UdpTransportClient(UdpTransportOptions? options = null) => _options = options ?? new UdpTransportOptions();

    /// <summary>
    /// Opens an unauthenticated loopback session. This is only the local trusted path: the client must
    /// enable <see cref="UdpTransportOptions.AllowLoopbackTrusted"/> and the address must be loopback.
    /// </summary>
    /// <inheritdoc />
    public async ValueTask<ISessionChannel> ConnectAsync(TransportAddress address, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ct.ThrowIfCancellationRequested();

        if (!_options.AllowLoopbackTrusted || !UdpTransportListener.IsLoopbackHost(address.Host))
        {
            throw new TransportException(new TransportError(
                TransportErrorCode.Unsupported,
                "An unauthenticated session is only available on the explicit local loopback trusted path."));
        }

        UdpSession session = await ConnectRawAsync(address, ct).ConfigureAwait(false);
        session.MarkTrustedLoopback();
        return session;
    }

    /// <inheritdoc />
    public async ValueTask<ISessionChannel> ConnectSecureAsync(
        TransportAddress address,
        ConnectTokenCredential credential,
        CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ct.ThrowIfCancellationRequested();

        UdpSession session = await ConnectRawAsync(address, ct).ConfigureAwait(false);
        var attached = false;
        try
        {
            using var handshake = new ClientTokenHandshake(credential, _options.RandomSource);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(_options.SecureHandshakeTimeout);

            try
            {
                await session.SendAsync(
                        handshake.CreateRequest(),
                        new SendOptions(ChannelKind.Control, DeliveryMode.ReliableOrdered),
                        timeout.Token)
                    .ConfigureAwait(false);

                while (true)
                {
                    TransportReceiveResult received = await session.ReceiveAsync(timeout.Token).ConfigureAwait(false);
                    if (!received.Success)
                    {
                        throw new TransportException(new TransportError(
                            TransportErrorCode.Security,
                            "The connection closed before the token handshake completed."));
                    }

                    if (received.Channel != ChannelKind.Control)
                    {
                        continue;
                    }

                    ClientTokenHandshakeStatus status = handshake.HandleChallenge(
                        received.Payload.Span,
                        out byte[]? response);
                    if (status == ClientTokenHandshakeStatus.Rejected || response is null)
                    {
                        await session.CloseAsync(TransportCloseReason.TokenRejected).ConfigureAwait(false);
                        throw new TransportException(new TransportError(
                            TransportErrorCode.Security,
                            "The server token challenge could not be verified."));
                    }

                    await session.SendAsync(
                            response,
                            new SendOptions(ChannelKind.Control, DeliveryMode.ReliableOrdered),
                            timeout.Token)
                        .ConfigureAwait(false);
                    ISessionChannel channel = handshake.CreateChannel(session);
                    attached = true;
                    return channel;
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                await session.CloseAsync(TransportCloseReason.TokenRejected).ConfigureAwait(false);
                throw new TransportException(new TransportError(
                    TransportErrorCode.Timeout,
                    "The token handshake did not complete before its deadline."));
            }
        }
        finally
        {
            if (!attached)
            {
                await session.CloseAsync(TransportCloseReason.TokenRejected).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        foreach (var session in _sessions)
        {
            await session.DisposeAsync().ConfigureAwait(false);
        }

        _sessions.Clear();
    }

    private async ValueTask<UdpSession> ConnectRawAsync(TransportAddress address, CancellationToken ct)
    {
        // One manager per session: a manager returns the same peer for a second connect to one address.
        var host = new UdpHost(_options);
        var connected = false;

        try
        {
            if (!host.Manager.Start())
            {
                throw new TransportException(new TransportError(TransportErrorCode.Internal, "Could not open a UDP port."));
            }

            var peer = host.Manager.Connect(address.Host, address.Port, _options.ProtocolKey);
            var session = host.Session(peer);
            session.Release = () => host.Manager.Stop();

            await session.Connected.Task.WaitAsync(ct).ConfigureAwait(false);

            connected = true;
            _sessions.Add(session);
            return session;
        }
        finally
        {
            if (!connected)
            {
                host.Manager.Stop();
            }
        }
    }
}
