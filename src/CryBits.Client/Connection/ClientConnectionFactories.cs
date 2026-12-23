using CryBits.Client.Login;
using CryBits.Core.Hashing;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Loopback;
using CryBits.Networking.Udp;

namespace CryBits.Client.Connection;

/// <summary>
/// Opens UDP client connections from typed options.
/// </summary>
/// <remarks>
/// A new <see cref="UdpTransportClient"/> is created per connection attempt so a failed attempt never
/// leaves a half-open channel behind. A session presents a connect token over the encrypted token
/// handshake; the explicit local loopback trusted path is the only unauthenticated option.
/// </remarks>
public sealed class UdpClientConnectionFactory : IClientConnectionFactory, IClientLoginFactory
{
    private readonly ClientConnectionOptions _options;
    private readonly LoginTrustStore _trustStore;

    /// <summary>Creates the factory.</summary>
    /// <param name="options">The client connection options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public UdpClientConnectionFactory(ClientConnectionOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        Address = new TransportAddress(options.Host, options.Port);
        _trustStore = new LoginTrustStore(options.PinStorePath);
    }

    /// <summary>The endpoint the factory dials.</summary>
    public TransportAddress Address { get; }

    /// <summary>Whether this configuration selects the explicit local loopback trusted path.</summary>
    public bool UsesTrustedLoopback =>
        _options.TrustMode is null && UdpTransportListener.IsLoopbackHost(_options.Host);

    /// <inheritdoc />
    public IClientLogin CreateLogin(ContentHash contractHash, string clientVersion) =>
        new TlsLoginClient(_options, _trustStore, contractHash, clientVersion);

    /// <inheritdoc />
    public async ValueTask<IClientConnection> ConnectAsync(CancellationToken ct)
    {
        if (!UsesTrustedLoopback)
        {
            throw new TransportException(new TransportError(
                TransportErrorCode.Unsupported,
                "A remote or explicitly trusted connection requires a connect token from the TLS login endpoint."));
        }

        var client = new UdpTransportClient(TrustedOptions());
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(_options.HandshakeTimeoutSeconds));
        try
        {
            ISessionChannel channel = await client.ConnectAsync(Address, deadline.Token).ConfigureAwait(false);
            return new OwnedTransportClientConnection(channel, client);
        }
        catch
        {
            await client.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <inheritdoc />
    public async ValueTask<IClientConnection> ConnectAsync(ConnectTokenCredential credential, CancellationToken ct)
    {
        var client = new UdpTransportClient();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(_options.HandshakeTimeoutSeconds));
        try
        {
            ISessionChannel channel = await client
                .ConnectSecureAsync(Address, credential, deadline.Token)
                .ConfigureAwait(false);
            return new OwnedTransportClientConnection(channel, client);
        }
        catch
        {
            await client.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private UdpTransportOptions TrustedOptions() => new() { AllowLoopbackTrusted = true };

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
