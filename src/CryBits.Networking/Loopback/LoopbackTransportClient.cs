using CryBits.Networking.Abstractions;

namespace CryBits.Networking.Loopback;

/// <summary>
/// Opens loopback connections to listeners registered with the same <see cref="LoopbackNetwork"/>.
/// </summary>
/// <remarks>
/// The client owns its sessions' fault stream seed: two clients with different seeds experience
/// different loss, duplication, and reordering against the same listener.
/// </remarks>
public sealed class LoopbackTransportClient : ITransportClient
{
    private readonly LoopbackNetwork _network;
    private readonly ulong _faultSeed;
    private readonly List<LoopbackSession> _sessions = [];
    private bool _disposed;

    /// <summary>Creates a client.</summary>
    /// <param name="network">The network to connect through.</param>
    /// <param name="faultSeed">An extra seed mixed into the network's fault seed.</param>
    internal LoopbackTransportClient(LoopbackNetwork network, ulong faultSeed)
    {
        _network = network;
        _faultSeed = faultSeed;
    }

    /// <inheritdoc />
    public ValueTask<ISessionChannel> ConnectAsync(TransportAddress address, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ct.ThrowIfCancellationRequested();

        if (!_network.TryGetListener(address, out var listener))
        {
            throw new TransportException(new TransportError(
                TransportErrorCode.Unsupported,
                $"No loopback listener is bound to {address}."));
        }

        var (client, server) = _network.Connect(listener, _faultSeed);
        listener.Accept(server);
        _sessions.Add(client);
        return ValueTask.FromResult<ISessionChannel>(client);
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
            await session.CloseAsync(TransportCloseReason.Normal).ConfigureAwait(false);
        }

        _sessions.Clear();
    }
}
