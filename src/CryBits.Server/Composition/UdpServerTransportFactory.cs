using CryBits.Networking.Abstractions;
using CryBits.Networking.Security;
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
    private readonly ConnectTokenAuthority? _authority;
    private readonly TimeProvider _timeProvider;
    private readonly Func<long>? _monotonicMilliseconds;

    /// <summary>Creates the factory.</summary>
    /// <param name="network">The listener address and token limits.</param>
    /// <param name="maxSessions">How many sessions the listener accepts at once.</param>
    /// <param name="authority">The shared connect-token authority, or <see langword="null"/> only for an explicitly loopback-trusted listener.</param>
    /// <param name="timeProvider">The wall clock used for token expiry checks.</param>
    /// <param name="monotonicMilliseconds">The monotonic clock used for handshake timeouts and key retention.</param>
    /// <exception cref="ArgumentNullException"><paramref name="network"/> is <see langword="null"/>.</exception>
    public UdpServerTransportFactory(
        ServerNetworkOptions network,
        int maxSessions,
        ConnectTokenAuthority? authority = null,
        TimeProvider? timeProvider = null,
        Func<long>? monotonicMilliseconds = null)
    {
        _network = network ?? throw new ArgumentNullException(nameof(network));
        _maxSessions = maxSessions;
        _authority = authority;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _monotonicMilliseconds = monotonicMilliseconds;
    }

    /// <inheritdoc />
    public ValueTask<ITransportListener> CreateAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var options = new UdpTransportOptions
        {
            MaxSessions = _maxSessions,
            AllowLoopbackTrusted = _network.AllowLoopbackTrusted,
            SecureHandshakeTimeout = TimeSpan.FromSeconds(Math.Max(1, _network.LoginHandshakeTimeoutSeconds)),
            MaxPendingSecureHandshakes = _network.MaxPendingSecureHandshakes,
            MaxPendingSecureHandshakesPerAddress = _network.MaxPendingSecureHandshakesPerAddress,
            TimeProvider = _timeProvider,
            MonotonicMilliseconds = _monotonicMilliseconds,
        };
        return ValueTask.FromResult<ITransportListener>(new UdpTransportListener(
            new TransportAddress(_network.ListenHost, _network.ListenPort),
            options,
            _authority));
    }
}
