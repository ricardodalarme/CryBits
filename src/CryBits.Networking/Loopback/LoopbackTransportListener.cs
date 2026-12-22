using CryBits.Networking.Abstractions;
using CryBits.Networking.Channels;

namespace CryBits.Networking.Loopback;

/// <summary>
/// A loopback listener that accepts connections made through a <see cref="LoopbackNetwork"/>.
/// </summary>
/// <remarks>
/// Acceptance is immediate: connecting places the server endpoint on the listener's accept queue, so a
/// test can accept without pumping. The accepted sessions are still driven by
/// <see cref="LoopbackNetwork.Pump"/>.
/// </remarks>
public sealed class LoopbackTransportListener : ITransportListener
{
    private readonly LoopbackNetwork _network;
    private readonly Queue<LoopbackSession> _accepted = [];
    private readonly AsyncSignal _signal = new();
    private bool _disposed;

    /// <summary>Creates a listener bound to <paramref name="address"/>.</summary>
    /// <param name="network">The owning network.</param>
    /// <param name="address">The address to bind.</param>
    internal LoopbackTransportListener(LoopbackNetwork network, TransportAddress address)
    {
        _network = network;
        LocalAddress = address;
    }

    /// <inheritdoc />
    public TransportAddress LocalAddress { get; }

    /// <inheritdoc />
    public async ValueTask<ISessionChannel> AcceptAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        while (true)
        {
            if (_accepted.Count > 0)
            {
                return _accepted.Dequeue();
            }

            if (_disposed)
            {
                throw TransportException.Closed(TransportCloseReason.ServerShutdown);
            }

            await _signal.WaitAsync(ct).ConfigureAwait(false);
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
        _network.RemoveListener(this);
        _signal.Set();

        while (_accepted.Count > 0)
        {
            await _accepted.Dequeue().CloseAsync(TransportCloseReason.ServerShutdown).ConfigureAwait(false);
        }
    }

    /// <summary>Places an accepted server endpoint on the accept queue.</summary>
    /// <param name="session">The accepted session.</param>
    internal void Accept(LoopbackSession session)
    {
        _accepted.Enqueue(session);
        _signal.Set();
    }
}
