using CryBits.Networking.Abstractions;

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

    /// <inheritdoc />
    public async ValueTask<ISessionChannel> ConnectAsync(TransportAddress address, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ct.ThrowIfCancellationRequested();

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
}
