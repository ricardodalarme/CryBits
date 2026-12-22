using CryBits.Networking.Abstractions;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;

namespace CryBits.Networking.Udp;

/// <summary>
/// Accepts game sessions over UDP through LiteNetLib.
/// </summary>
/// <remarks>
/// Traffic is not encrypted and clients are not authenticated. Do not expose a listener to the
/// internet.
/// </remarks>
public sealed class UdpTransportListener : ITransportListener
{
    private readonly UdpHost _host;
    private readonly Channel<UdpSession> _accepted;
    private bool _disposed;

    /// <summary>Starts listening. Port 0 picks a free port, reported by <see cref="LocalAddress"/>.</summary>
    /// <param name="address">The IP address or host name to bind, and the port.</param>
    /// <param name="options">The transport settings.</param>
    /// <exception cref="TransportException">The address cannot be bound.</exception>
    public UdpTransportListener(TransportAddress address, UdpTransportOptions? options = null)
    {
        var settings = options ?? new UdpTransportOptions();
        _accepted = Channel.CreateBounded<UdpSession>(settings.MaxSessions);
        _host = new UdpHost(settings, Queue);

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

    private void Queue(UdpSession session)
    {
        if (!_accepted.Writer.TryWrite(session))
        {
            // Nobody is accepting. Refuse rather than hold sessions without limit.
            _ = session.CloseAsync(TransportCloseReason.ServerShutdown).AsTask();
        }
    }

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
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _accepted.Writer.TryComplete();

        await Task.WhenAll(_host.Sessions
            .Select(session => session.CloseAsync(TransportCloseReason.ServerShutdown).AsTask())).ConfigureAwait(false);

        _host.Manager.Stop();
    }
}
