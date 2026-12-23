using System.Net;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Security;
using CryBits.Networking.Tests.Security;
using CryBits.Networking.Udp;

namespace CryBits.Networking.Tests;

/// <summary>Runs the connect-token encrypted game transport over real loopback UDP sockets.</summary>
public sealed class UdpSecurityTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Rig : IAsyncDisposable
    {
        private readonly long _nowUtcMs;

        public Rig(
            int lifetimeMs = 60_000,
            TimeSpan? handshakeTimeout = null,
            TimeSpan? clientHandshakeTimeout = null,
            int maxSessions = 8)
        {
            _nowUtcMs = TimeProvider.System.GetUtcNow().ToUnixTimeMilliseconds();
            Authority = new ConnectTokenAuthority(
                serverStartUtcMs: _nowUtcMs - 10_000,
                lifetimeMilliseconds: lifetimeMs,
                random: new CountingRandomSource(0x30));
            TimeSpan serverTimeout = handshakeTimeout ?? TimeSpan.FromSeconds(2);
            var serverOptions = new UdpTransportOptions
            {
                MaxSessions = maxSessions,
                SecureHandshakeTimeout = serverTimeout,
                RandomSource = new CountingRandomSource(0x50),
            };
            var clientOptions = serverOptions with
            {
                SecureHandshakeTimeout = clientHandshakeTimeout ?? serverTimeout,
            };
            Listener = new UdpTransportListener(new TransportAddress("127.0.0.1", 0), serverOptions, Authority);
            Client = new UdpTransportClient(clientOptions);
            ClientOptions = clientOptions;
        }

        public ConnectTokenAuthority Authority { get; }

        public UdpTransportListener Listener { get; }

        public UdpTransportClient Client { get; }

        public UdpTransportOptions ClientOptions { get; }

        public IssuedConnectToken Issue(IPAddress boundAddress, long credentialVersion = 3) =>
            Authority.Issue(
                Guid.Parse("00112233-4455-6677-8899-aabbccddeeff"),
                credentialVersion,
                CanonicalClientAddress.From(boundAddress),
                TimeProvider.System.GetUtcNow().ToUnixTimeMilliseconds());

        public async ValueTask DisposeAsync()
        {
            await Client.DisposeAsync();
            await Listener.DisposeAsync();
            Authority.Dispose();
        }
    }

    private static ConnectTokenCredential Credential(IssuedConnectToken issued) =>
        new(issued.Token, issued.ClientToServerRootKey, issued.ServerToClientRootKey);

    [Fact]
    public async Task Secure_connect_completes_the_token_handshake_and_round_trips_encrypted_payloads()
    {
        await using var rig = new Rig();
        using IssuedConnectToken issued = rig.Issue(IPAddress.Loopback);

        var accepting = rig.Listener.AcceptAsync(Ct).AsTask();
        await using ISessionChannel client = await rig.Client
            .ConnectSecureAsync(rig.Listener.LocalAddress, Credential(issued), Ct);
        await using ISessionChannel server = await accepting.WaitAsync(TestSessions.Timeout, Ct);

        Assert.NotNull(client);
        Assert.False(client.IsTrustedLoopback);
        Assert.True(server is SecureSessionChannel);
        Assert.NotNull(server.SecureClaims);
        Assert.Equal(Guid.Parse("00112233-4455-6677-8899-aabbccddeeff"), server.SecureClaims!.Value.AccountId);
        Assert.Equal(3, server.SecureClaims.Value.CredentialVersion);
        Assert.Equal(issued.TokenId, server.SecureClaims.Value.TokenId);

        var secret = "meet at the fountain at dusk"u8.ToArray();
        await client.SendAsync(secret, new SendOptions(ChannelKind.Control, DeliveryMode.ReliableOrdered), Ct);
        TransportReceiveResult received = await TestSessions.ReceiveAsync(server);
        Assert.True(received.Success);
        Assert.Equal(ChannelKind.Control, received.Channel);
        Assert.Equal(secret, received.Payload.ToArray());

        var answer = "on my way"u8.ToArray();
        await server.SendAsync(answer, new SendOptions(ChannelKind.Snapshots, DeliveryMode.Unreliable), Ct);
        TransportReceiveResult response = await TestSessions.ReceiveAsync(client);
        Assert.True(response.Success);
        Assert.Equal(ChannelKind.Snapshots, response.Channel);
        Assert.Equal(answer, response.Payload.ToArray());
    }

    [Fact]
    public async Task Peers_without_a_token_do_not_take_player_slots()
    {
        await using var rig = new Rig(handshakeTimeout: TimeSpan.FromSeconds(20), maxSessions: 4);
        await using var silent = new UdpTransportClient(new UdpTransportOptions { AllowLoopbackTrusted = true });
        var waiting = new List<ISessionChannel>();
        for (var index = 0; index < 4; index++)
        {
            waiting.Add(await silent.ConnectAsync(rig.Listener.LocalAddress, Ct));
        }

        // One address may hold at most two pending handshakes, so the other two are turned away
        // while player slots stay untouched.
        Assert.True(SpinWait.SpinUntil(() => waiting.Count(static peer => peer.CloseReason is null) <= 2, TestSessions.Timeout));
        Assert.Equal(2, rig.Listener.PendingHandshakes);
        Assert.Equal(2, waiting.Count(static peer => peer.CloseReason is null));
    }

    [Fact]
    public async Task A_valid_token_is_refused_when_all_player_slots_are_full()
    {
        await using var rig = new Rig(maxSessions: 2);

        using IssuedConnectToken firstToken = rig.Issue(IPAddress.Loopback);
        var firstAccept = rig.Listener.AcceptAsync(Ct).AsTask();
        await using ISessionChannel firstClient = await rig.Client
            .ConnectSecureAsync(rig.Listener.LocalAddress, Credential(firstToken), Ct);
        await using ISessionChannel firstServer = await firstAccept.WaitAsync(TestSessions.Timeout, Ct);

        using IssuedConnectToken secondToken = rig.Issue(IPAddress.Loopback);
        var secondAccept = rig.Listener.AcceptAsync(Ct).AsTask();
        await using ISessionChannel secondClient = await rig.Client
            .ConnectSecureAsync(rig.Listener.LocalAddress, Credential(secondToken), Ct);
        await using ISessionChannel secondServer = await secondAccept.WaitAsync(TestSessions.Timeout, Ct);

        // Both player slots are now full; one more peer with a valid token must be refused
        // without displacing existing players or being accepted.
        using IssuedConnectToken thirdToken = rig.Issue(IPAddress.Loopback);
        using var acceptDeadline = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        acceptDeadline.CancelAfter(TimeSpan.FromMilliseconds(400));
        var thirdAccept = rig.Listener.AcceptAsync(acceptDeadline.Token).AsTask();

        await using ISessionChannel thirdClient = await rig.Client
            .ConnectSecureAsync(rig.Listener.LocalAddress, Credential(thirdToken), Ct);

        Assert.True(SpinWait.SpinUntil(() => thirdClient.CloseReason is not null, TestSessions.Timeout));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await thirdAccept.WaitAsync(TestSessions.Timeout, Ct));
        Assert.Null(firstClient.CloseReason);
        Assert.Null(secondClient.CloseReason);
    }

    [Fact]
    public async Task A_peer_without_a_token_that_sends_a_large_message_is_closed()
    {
        await using var rig = new Rig(handshakeTimeout: TimeSpan.FromSeconds(20));
        await using var loud = new UdpTransportClient(new UdpTransportOptions { AllowLoopbackTrusted = true });
        await using ISessionChannel peer = await loud.ConnectAsync(rig.Listener.LocalAddress, Ct);

        await peer.SendAsync(new byte[4096], new SendOptions(ChannelKind.Bulk, DeliveryMode.ReliableOrdered), Ct);

        Assert.True(SpinWait.SpinUntil(() => peer.CloseReason is not null, TestSessions.Timeout));
    }

    [Fact]
    public async Task A_consumed_token_cannot_open_a_second_session()
    {
        await using var rig = new Rig(
            handshakeTimeout: TimeSpan.FromSeconds(5),
            clientHandshakeTimeout: TimeSpan.FromMilliseconds(400));
        using IssuedConnectToken issued = rig.Issue(IPAddress.Loopback);
        ConnectTokenCredential credential = Credential(issued);

        var accepting = rig.Listener.AcceptAsync(Ct).AsTask();
        await using ISessionChannel first = await rig.Client.ConnectSecureAsync(rig.Listener.LocalAddress, credential, Ct);
        await using ISessionChannel server = await accepting.WaitAsync(TestSessions.Timeout, Ct);
        var captured = ((SecureSessionChannel)server).SecureClaims;
        Assert.NotNull(captured);

        // Replaying the same token from the same address is refused silently; the handshake times out.
        var error = await Assert.ThrowsAsync<TransportException>(
            async () => await rig.Client.ConnectSecureAsync(rig.Listener.LocalAddress, credential, Ct));
        Assert.Equal(TransportErrorCode.Timeout, error.TransportErrorValue.Code);
    }

    [Fact]
    public async Task A_token_bound_to_another_address_is_ignored()
    {
        await using var rig = new Rig(
            handshakeTimeout: TimeSpan.FromSeconds(5),
            clientHandshakeTimeout: TimeSpan.FromMilliseconds(400));
        using IssuedConnectToken issued = rig.Issue(IPAddress.Parse("198.51.100.24"));

        var error = await Assert.ThrowsAsync<TransportException>(
            async () => await rig.Client.ConnectSecureAsync(rig.Listener.LocalAddress, Credential(issued), Ct));
        Assert.Equal(TransportErrorCode.Timeout, error.TransportErrorValue.Code);
    }

    [Fact]
    public async Task A_wrong_root_key_fails_the_challenge_before_the_session_exists()
    {
        await using var rig = new Rig(handshakeTimeout: TimeSpan.FromMilliseconds(600));
        using IssuedConnectToken issued = rig.Issue(IPAddress.Loopback);
        byte[] wrongRoot = issued.ServerToClientRootKey.ToArray();
        wrongRoot[0] ^= 0x55;
        var altered = new ConnectTokenCredential(
            issued.Token,
            issued.ClientToServerRootKey,
            wrongRoot);

        // The token decryption succeeds, but a client with a different root key cannot verify the challenge.
        var error = await Assert.ThrowsAsync<TransportException>(
            async () => await rig.Client.ConnectSecureAsync(rig.Listener.LocalAddress, altered, Ct));
        Assert.Equal(TransportErrorCode.Security, error.TransportErrorValue.Code);
    }

    [Fact]
    public async Task A_wrong_client_root_key_never_creates_a_server_session()
    {
        await using var rig = new Rig(handshakeTimeout: TimeSpan.FromMilliseconds(500));
        using IssuedConnectToken issued = rig.Issue(IPAddress.Loopback);
        byte[] wrongRoot = issued.ClientToServerRootKey.ToArray();
        wrongRoot[0] ^= 0x55;
        var credential = new ConnectTokenCredential(
            issued.Token,
            wrongRoot,
            issued.ServerToClientRootKey);
        using var acceptDeadline = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        acceptDeadline.CancelAfter(TimeSpan.FromMilliseconds(400));
        var accepting = rig.Listener.AcceptAsync(acceptDeadline.Token).AsTask();

        await using ISessionChannel client = await rig.Client.ConnectSecureAsync(rig.Listener.LocalAddress, credential, Ct);
        await client.SendAsync("hello"u8.ToArray(), new SendOptions(ChannelKind.Control, DeliveryMode.ReliableOrdered), Ct);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await accepting.WaitAsync(TestSessions.Timeout, Ct));
    }

    [Fact]
    public async Task A_tampered_token_is_refused_silently_and_never_creates_a_session()
    {
        await using var rig = new Rig(
            handshakeTimeout: TimeSpan.FromSeconds(5),
            clientHandshakeTimeout: TimeSpan.FromMilliseconds(400));
        using IssuedConnectToken issued = rig.Issue(IPAddress.Loopback);
        byte[] token = issued.Token.ToArray();
        token[100] ^= 0x10;
        var credential = new ConnectTokenCredential(
            token,
            issued.ClientToServerRootKey,
            issued.ServerToClientRootKey);

        var error = await Assert.ThrowsAsync<TransportException>(
            async () => await rig.Client.ConnectSecureAsync(rig.Listener.LocalAddress, credential, Ct));
        Assert.Equal(TransportErrorCode.Timeout, error.TransportErrorValue.Code);
    }

    [Fact]
    public async Task An_untrusted_plaintext_connect_is_refused_by_default()
    {
        await using var rig = new Rig();

        var error = await Assert.ThrowsAsync<TransportException>(
            async () => await rig.Client.ConnectAsync(rig.Listener.LocalAddress, Ct));
        Assert.Equal(TransportErrorCode.Unsupported, error.TransportErrorValue.Code);
    }

    [Fact]
    public void A_non_loopback_listener_rejects_the_loopback_trusted_option()
    {
        var options = new UdpTransportOptions { AllowLoopbackTrusted = true };
        Assert.Throws<ArgumentException>(() => new UdpTransportListener(
            new TransportAddress("0.0.0.0", 0),
            options));
    }
}
