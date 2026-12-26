using CryBits.Client.Login;
using CryBits.Client.Startup;
using CryBits.Core.Hashing;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Udp;

namespace CryBits.Client.Connection;

/// <summary>
/// Opens UDP client connections from typed options.
/// </summary>
/// <remarks>
/// A new <see cref="UdpTransportClient"/> is created per connection attempt so a failed attempt never
/// leaves a half-open channel behind. A session presents a connect token over the encrypted token
/// handshake.
/// </remarks>
public sealed class UdpClientConnectionFactory : IClientConnectionFactory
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

    /// <inheritdoc />
    public IClientLogin CreateLogin(ContentHash contractHash, string clientVersion) =>
        new TlsLoginClient(_options, _trustStore, contractHash, clientVersion);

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
