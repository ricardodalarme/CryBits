using CryBits.Net.Abstractions;
using CryBits.Net.Loopback;
using CryBits.Server.Composition;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CryBits.Offline.Host;

/// <summary>
/// Binds an in-memory loopback listener for the embedded server.
/// </summary>
/// <remarks>
/// The listener is a real <see cref="ITransportListener"/> over <see cref="LoopbackNetwork"/>; it binds no
/// operating-system socket, needs no certificate, and needs no port. The server runtime sees the production
/// accept loop, session manager, and framing, which is what makes the offline host a parity harness rather
/// than a second server implementation.
/// </remarks>
public sealed class LoopbackServerTransportFactory : IServerTransportFactory
{
    private readonly LoopbackNetwork _network;
    private readonly TransportAddress _address;

    /// <summary>Creates the factory.</summary>
    /// <param name="network">The loopback network.</param>
    /// <param name="address">The listener address.</param>
    /// <exception cref="ArgumentNullException"><paramref name="network"/> is <see langword="null"/>.</exception>
    public LoopbackServerTransportFactory(LoopbackNetwork network, TransportAddress address)
    {
        _network = network ?? throw new ArgumentNullException(nameof(network));
        _address = address;
    }

    /// <summary>The address the listener is bound to.</summary>
    public TransportAddress Address => _address;

    /// <inheritdoc />
    public ValueTask<ITransportListener> CreateAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<ITransportListener>(_network.CreateListener(_address));
}

/// <summary>
/// Advances the loopback network's virtual clock.
/// </summary>
/// <remarks>
/// The loopback fabric is deterministic and does nothing on its own: every delivered packet is the result of
/// a <see cref="LoopbackNetwork.Pump"/> call. A short real-time interval keeps a single-player session
/// responsive while the virtual latency stays zero.
/// </remarks>
public sealed class LoopbackPumpService : BackgroundService
{
    private readonly LoopbackNetwork _network;
    private readonly ILogger<LoopbackPumpService> _logger;

    /// <summary>Creates the pump.</summary>
    /// <param name="network">The network to advance.</param>
    /// <param name="logger">The logger.</param>
    public LoopbackPumpService(LoopbackNetwork network, ILogger<LoopbackPumpService> logger)
    {
        _network = network ?? throw new ArgumentNullException(nameof(network));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>The number of successful pumps.</summary>
    public long Pumps { get; private set; }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromMilliseconds(1);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                _network.Pump(interval);
                Pumps++;
                await Task.Delay(interval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "The offline loopback pump failed.");
            }
        }
    }
}
