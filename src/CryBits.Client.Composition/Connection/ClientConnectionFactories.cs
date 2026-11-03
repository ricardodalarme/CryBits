using CryBits.Net.Abstractions;
using CryBits.Net.Loopback;
using CryBits.Net.Quic;

namespace CryBits.Client.Composition.Connection;

/// <summary>
/// Opens QUIC client connections from typed options.
/// </summary>
/// <remarks>
/// A new <see cref="QuicTransportClient"/> is created per connection attempt so a failed attempt never
/// leaves a half-open channel behind. The trust decision is taken from the options and validated by the
/// transport: an unpinned, untrusted chain is rejected before the protocol handshake starts.
/// </remarks>
public sealed class QuicClientConnectionFactory : IClientConnectionFactory, IDisposable
{
    private readonly ClientConnectionOptions _options;
    private readonly QuicTransportOptions _transport;
    private readonly TransportAddress _address;

    /// <summary>Creates the factory.</summary>
    /// <param name="options">The client connection options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public QuicClientConnectionFactory(ClientConnectionOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));

        _address = new TransportAddress(options.Host, options.Port);
        _transport = new QuicTransportOptions
        {
            PinnedServerFingerprint = options.ServerCertificateFingerprint,
            CertificatePath = options.ServerCertificatePath,
            CertificatePassword = options.ServerCertificatePassword,
            HandshakeTimeoutSeconds = options.HandshakeTimeoutSeconds,
        };
    }

    /// <summary>The endpoint the factory dials.</summary>
    public TransportAddress Address => _address;

    /// <summary>The transport options the factory applies.</summary>
    public QuicTransportOptions TransportOptions => _transport;

    /// <inheritdoc />
    public async ValueTask<IClientConnection> ConnectAsync(CancellationToken ct)
    {
        var client = new QuicTransportClient(_transport);
        try
        {
            ISessionChannel channel = await client.ConnectAsync(_address, ct).ConfigureAwait(false);
            return new OwnedTransportClientConnection(channel, client);
        }
        catch
        {
            await client.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        // The factory owns no session; each connection owns its client. Disposal exists so the container
        // can release the factory without a special case.
    }

    private sealed class OwnedTransportClientConnection : IClientConnection
    {
        private readonly TransportClientConnection _connection;
        private readonly ITransportClient _owner;

        public OwnedTransportClientConnection(ISessionChannel channel, ITransportClient owner)
        {
            _connection = new TransportClientConnection(channel);
            _owner = owner;
        }

        public bool IsConnected => _connection.IsConnected;

        public Guid TransportSessionId => _connection.TransportSessionId;

        public ValueTask<ClientReceiveResult> ReceiveAsync(CancellationToken ct) => _connection.ReceiveAsync(ct);

        public ValueTask SendControlAsync(ushort messageId, ReadOnlyMemory<byte> payload, CancellationToken ct) =>
            _connection.SendControlAsync(messageId, payload, ct);

        public ValueTask SendCommandAsync(ushort messageId, ReadOnlyMemory<byte> payload, CancellationToken ct) =>
            _connection.SendCommandAsync(messageId, payload, ct);

        public ValueTask SendBulkAsync(ushort messageId, ReadOnlyMemory<byte> payload, CancellationToken ct) =>
            _connection.SendBulkAsync(messageId, payload, ct);

        public ValueTask SendFramedAsync(
            ChannelKind channel,
            ReadOnlyMemory<byte> framedPayload,
            CancellationToken ct) =>
            _connection.SendFramedAsync(channel, framedPayload, ct);

        public async ValueTask CloseAsync(TransportCloseReason reason)
        {
            await _connection.CloseAsync(reason).ConfigureAwait(false);
            await _owner.DisposeAsync().ConfigureAwait(false);
        }

        public async ValueTask DisposeAsync()
        {
            await _connection.DisposeAsync().ConfigureAwait(false);
            await _owner.DisposeAsync().ConfigureAwait(false);
        }
    }
}

/// <summary>
/// Opens loopback client connections for the offline host.
/// </summary>
/// <remarks>
/// The network is supplied by the offline composition. It binds no operating-system socket, so a
/// single-player session needs no listener port, no firewall rule, and no certificate. The virtual clock is
/// pumped by the offline host alongside the server tick.
/// </remarks>
public sealed class LoopbackClientConnectionFactory : IClientConnectionFactory
{
    private readonly LoopbackNetwork _network;
    private readonly TransportAddress _address;

    /// <summary>Creates the factory.</summary>
    /// <param name="network">The loopback network the embedded server listens on.</param>
    /// <param name="address">The listener address.</param>
    /// <exception cref="ArgumentNullException"><paramref name="network"/> is <see langword="null"/>.</exception>
    public LoopbackClientConnectionFactory(LoopbackNetwork network, TransportAddress address)
    {
        _network = network ?? throw new ArgumentNullException(nameof(network));
        _address = address;
    }

    /// <inheritdoc />
    public async ValueTask<IClientConnection> ConnectAsync(CancellationToken ct)
    {
        ITransportClient client = _network.CreateClient();
        ISessionChannel channel = await client.ConnectAsync(_address, ct).ConfigureAwait(false);
        return new OwnedLoopbackConnection(channel, client);
    }

    private sealed class OwnedLoopbackConnection : IClientConnection
    {
        private readonly TransportClientConnection _connection;
        private readonly ITransportClient _owner;

        public OwnedLoopbackConnection(ISessionChannel channel, ITransportClient owner)
        {
            _connection = new TransportClientConnection(channel);
            _owner = owner;
        }

        public bool IsConnected => _connection.IsConnected;

        public Guid TransportSessionId => _connection.TransportSessionId;

        public ValueTask<ClientReceiveResult> ReceiveAsync(CancellationToken ct) => _connection.ReceiveAsync(ct);

        public ValueTask SendControlAsync(ushort messageId, ReadOnlyMemory<byte> payload, CancellationToken ct) =>
            _connection.SendControlAsync(messageId, payload, ct);

        public ValueTask SendCommandAsync(ushort messageId, ReadOnlyMemory<byte> payload, CancellationToken ct) =>
            _connection.SendCommandAsync(messageId, payload, ct);

        public ValueTask SendBulkAsync(ushort messageId, ReadOnlyMemory<byte> payload, CancellationToken ct) =>
            _connection.SendBulkAsync(messageId, payload, ct);

        public ValueTask SendFramedAsync(
            ChannelKind channel,
            ReadOnlyMemory<byte> framedPayload,
            CancellationToken ct) =>
            _connection.SendFramedAsync(channel, framedPayload, ct);

        public async ValueTask CloseAsync(TransportCloseReason reason)
        {
            await _connection.CloseAsync(reason).ConfigureAwait(false);
            await _owner.DisposeAsync().ConfigureAwait(false);
        }

        public async ValueTask DisposeAsync()
        {
            await _connection.DisposeAsync().ConfigureAwait(false);
            await _owner.DisposeAsync().ConfigureAwait(false);
        }
    }
}
