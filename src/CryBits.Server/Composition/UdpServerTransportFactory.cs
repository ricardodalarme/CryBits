using CryBits.Networking.Abstractions;
using CryBits.Networking.Udp;
using CryBits.Server.Options;

namespace CryBits.Server.Composition;

/// <summary>
/// Creates the inbound transport listener.
/// </summary>
/// <remarks>
/// The factory is lazy so resolving the runtime graph never binds a socket. A test substitutes a loopback
/// or fake listener.
/// </remarks>
public interface IServerTransportFactory
{
    /// <summary>Creates the listener.</summary>
    /// <param name="cancellationToken">Cancels the bind.</param>
    /// <returns>The bound listener.</returns>
    ValueTask<ITransportListener> CreateAsync(CancellationToken cancellationToken);
}

/// <summary>Binds the UDP listener from typed server options.</summary>
public sealed class UdpServerTransportFactory : IServerTransportFactory
{
    private readonly ServerNetworkOptions _network;
    private readonly int _maxSessions;

    /// <summary>Creates the factory.</summary>
    /// <param name="network">The listener address.</param>
    /// <param name="maxSessions">How many sessions the listener accepts at once.</param>
    /// <exception cref="ArgumentNullException"><paramref name="network"/> is <see langword="null"/>.</exception>
    public UdpServerTransportFactory(ServerNetworkOptions network, int maxSessions)
    {
        _network = network ?? throw new ArgumentNullException(nameof(network));
        _maxSessions = maxSessions;
    }

    /// <inheritdoc />
    public ValueTask<ITransportListener> CreateAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult<ITransportListener>(new UdpTransportListener(
            new TransportAddress(_network.ListenHost, _network.ListenPort),
            new UdpTransportOptions { MaxSessions = _maxSessions }));
    }
}
