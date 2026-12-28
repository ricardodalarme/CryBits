using CryBits.Networking.Abstractions;
using CryBits.Networking.Security;

namespace CryBits.Networking.Tests.Security;

public sealed class TokenHandshakeTests
{
    private static readonly CanonicalClientAddress ClientAddress = CanonicalClientAddress.From(
        System.Net.IPAddress.Parse("203.0.113.9")
    );

    private static readonly Guid AccountId = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");

    private sealed class Rig : IDisposable
    {
        public Rig()
        {
            var random = new CountingRandomSource(0x10);
            Authority = new ConnectTokenAuthority(
                serverStartUtcMs: 1_000_000,
                lifetimeMilliseconds: 60_000,
                random: random,
                monotonicMilliseconds: () => Monotonic
            );
            Issued = Authority.Issue(AccountId, 7, ClientAddress, 1_000_001);
            Client = new ClientTokenHandshake(
                new ConnectTokenCredential(Issued.Token, Issued.ClientToServerRootKey, Issued.ServerToClientRootKey),
                new CountingRandomSource(0x90)
            );
            Server = new ServerTokenHandshake(Authority, new CountingRandomSource(0x40));
        }

        public ConnectTokenAuthority Authority { get; }

        public IssuedConnectToken Issued { get; }

        public ClientTokenHandshake Client { get; }

        public ServerTokenHandshake Server { get; }

        public long NowUtc { get; set; } = 1_000_010;

        public long Monotonic { get; set; }

        public void Dispose()
        {
            Client.Dispose();
            Server.Dispose();
            Issued.Dispose();
            Authority.Dispose();
        }
    }

    [Fact]
    public void Full_handshake_verifies_challenge_response_and_installs_the_same_keys()
    {
        using var rig = new Rig();
        var request = rig.Client.CreateRequest();
        Assert.Equal(155, request.Length);
        Assert.Equal(request, rig.Client.CreateRequest());

        Assert.Equal(
            ServerTokenHandshakeStatus.ChallengeSent,
            rig.Server.ReceiveRequest(
                request,
                ClientAddress,
                "203.0.113.9:5000",
                rig.NowUtc,
                rig.Monotonic,
                out var challenge
            )
        );
        Assert.NotNull(challenge);
        Assert.Equal(TokenHandshakeRecords.RecordSize, challenge!.Length);
        Assert.Equal(TokenHandshakeRecords.ChallengeType, challenge[0]);
        Assert.Equal(TokenHandshakeRecords.Version, challenge[1]);

        // A retransmitted request receives the exact cached challenge bytes.
        Assert.Equal(
            ServerTokenHandshakeStatus.RetransmitChallenge,
            rig.Server.ReceiveRequest(
                request,
                ClientAddress,
                "203.0.113.9:5000",
                rig.NowUtc,
                rig.Monotonic,
                out var retransmitted
            )
        );
        Assert.Equal(challenge, retransmitted);

        Assert.Equal(
            ClientTokenHandshakeStatus.ChallengeAccepted,
            rig.Client.HandleChallenge(challenge, out var response)
        );
        Assert.NotNull(response);
        Assert.Equal(TokenHandshakeRecords.RecordSize, response!.Length);
        Assert.Equal(TokenHandshakeRecords.ResponseType, response[0]);

        // A duplicate challenge is recognized and the exact response bytes are resent.
        Assert.Equal(
            ClientTokenHandshakeStatus.DuplicateChallenge,
            rig.Client.HandleChallenge(challenge, out var duplicate)
        );
        Assert.Equal(response, duplicate);

        Assert.Equal(
            ServerTokenHandshakeStatus.Accepted,
            rig.Server.ReceiveResponse(response, "203.0.113.9:5000", rig.NowUtc, rig.Monotonic, out var connection)
        );
        Assert.NotNull(connection);
        using (connection)
        {
            Assert.Equal(AccountId, connection!.Claims.AccountId);
            Assert.Equal(7, connection.Claims.CredentialVersion);
            Assert.Equal(rig.Issued.TokenId, connection.Claims.TokenId);
            Assert.Equal(ClientAddress, connection.Claims.BoundClientAddress);
            Assert.Equal(32, connection.ClientPacketKey.Length);
            Assert.Equal(32, connection.ServerPacketKey.Length);
            Assert.Equal(nameof(ServerTokenConnection), connection.ToString());
        }

        // The exact duplicate response is ignored, not accepted again; any other bytes are rejected.
        Assert.Equal(
            ServerTokenHandshakeStatus.DuplicateResponse,
            rig.Server.ReceiveResponse(response, "203.0.113.9:5000", rig.NowUtc, rig.Monotonic, out _)
        );
        var altered = response.ToArray();
        altered[^1] ^= 1;
        Assert.Equal(
            ServerTokenHandshakeStatus.Rejected,
            rig.Server.ReceiveResponse(altered, "203.0.113.9:5000", rig.NowUtc, rig.Monotonic, out _)
        );

        // A late token request after consumption is ignored.
        Assert.Equal(
            ServerTokenHandshakeStatus.Ignored,
            rig.Server.ReceiveRequest(request, ClientAddress, "203.0.113.9:5000", rig.NowUtc, rig.Monotonic, out _)
        );
    }

    [Fact]
    public async Task Client_and_server_channels_exchange_data_with_the_derived_keys()
    {
        using var rig = new Rig();
        (var clientInner, var serverInner) = DuplexChannel.Pair();
        var request = rig.Client.CreateRequest();
        Assert.Equal(
            ServerTokenHandshakeStatus.ChallengeSent,
            rig.Server.ReceiveRequest(request, ClientAddress, "203.0.113.9:5000", rig.NowUtc, 0, out var challenge)
        );
        Assert.Equal(
            ClientTokenHandshakeStatus.ChallengeAccepted,
            rig.Client.HandleChallenge(challenge!, out var response)
        );
        Assert.Equal(
            ServerTokenHandshakeStatus.Accepted,
            rig.Server.ReceiveResponse(response!, "203.0.113.9:5000", rig.NowUtc, 0, out var connection)
        );

        using (connection)
        {
            await using var client = rig.Client.CreateChannel(clientInner);
            await using var server = connection!.CreateChannel(serverInner);
            var payload = "secret chat line 42"u8.ToArray();
            await client.SendAsync(
                payload,
                new SendOptions(ChannelKind.Control, DeliveryMode.ReliableOrdered),
                CancellationToken.None
            );
            var received = await server.ReceiveAsync(CancellationToken.None);
            Assert.True(received.Success);
            Assert.Equal(ChannelKind.Control, received.Channel);
            Assert.Equal(payload, received.Payload.ToArray());
            Assert.DoesNotContain(
                "secret",
                System.Text.Encoding.ASCII.GetString(clientInner.Sent[0].Payload),
                StringComparison.Ordinal
            );
        }
    }

    [Fact]
    public void Address_binding_mismatch_is_ignored_without_a_challenge()
    {
        using var rig = new Rig();
        var request = rig.Client.CreateRequest();
        var otherAddress = CanonicalClientAddress.From(System.Net.IPAddress.Parse("203.0.113.10"));
        Assert.Equal(
            ServerTokenHandshakeStatus.Ignored,
            rig.Server.ReceiveRequest(request, otherAddress, "203.0.113.10:5000", rig.NowUtc, 0, out _)
        );
        Assert.False(rig.Server.IsPending);
    }

    [Fact]
    public void Pending_squatting_before_the_first_request_binds_one_owner_and_blocks_others()
    {
        using var rig = new Rig();
        var request = rig.Client.CreateRequest();

        // An attacker sharing the canonical address wins the pending race with a different port.
        Assert.Equal(
            ServerTokenHandshakeStatus.ChallengeSent,
            rig.Server.ReceiveRequest(
                request,
                ClientAddress,
                "203.0.113.9:6000",
                rig.NowUtc,
                0,
                out var attackerChallenge
            )
        );
        Assert.NotNull(attackerChallenge);

        // The legitimate client's request from another port is ignored and cannot displace the owner.
        Assert.Equal(
            ServerTokenHandshakeStatus.Ignored,
            rig.Server.ReceiveRequest(request, ClientAddress, "203.0.113.9:5000", rig.NowUtc, 0, out _)
        );

        // The attacker lacks the root keys: a response built without them never verifies.
        var forged = new byte[TokenHandshakeRecords.RecordSize];
        attackerChallenge!.CopyTo(forged, 0);
        forged[0] = TokenHandshakeRecords.ResponseType;
        Assert.Equal(
            ServerTokenHandshakeStatus.Ignored,
            rig.Server.ReceiveResponse(forged, "203.0.113.9:6000", rig.NowUtc, 0, out _)
        );
        Assert.False(rig.Server.IsAccepted);
    }

    [Fact]
    public void Altered_or_wrong_key_records_are_rejected_or_ignored_silently()
    {
        using var rig = new Rig();
        var request = rig.Client.CreateRequest();
        Assert.Equal(
            ServerTokenHandshakeStatus.ChallengeSent,
            rig.Server.ReceiveRequest(request, ClientAddress, "203.0.113.9:5000", rig.NowUtc, 0, out var challenge)
        );

        foreach (var offset in new[] { 0, 1, 2, 10, 26, 34, 45, 57 })
        {
            var tampered = challenge!.ToArray();
            tampered[offset] ^= 0x04;
            var client = new ClientTokenHandshake(
                new ConnectTokenCredential(
                    rig.Issued.Token,
                    rig.Issued.ClientToServerRootKey,
                    rig.Issued.ServerToClientRootKey
                ),
                new CountingRandomSource(0x77)
            );
            try
            {
                Assert.Equal(ClientTokenHandshakeStatus.Rejected, client.HandleChallenge(tampered, out _));
            }
            finally
            {
                client.Dispose();
            }
        }

        // A challenge from another token is rejected.
        var otherToken = rig.Authority.Issue(AccountId, 7, ClientAddress, 1_000_001);
        using (otherToken)
        {
            var otherClient = new ClientTokenHandshake(
                new ConnectTokenCredential(
                    otherToken.Token,
                    otherToken.ClientToServerRootKey,
                    otherToken.ServerToClientRootKey
                ),
                new CountingRandomSource(0x78)
            );
            try
            {
                Assert.Equal(ClientTokenHandshakeStatus.Rejected, otherClient.HandleChallenge(challenge!, out _));
            }
            finally
            {
                otherClient.Dispose();
            }
        }

        Assert.Equal(
            ClientTokenHandshakeStatus.ChallengeAccepted,
            rig.Client.HandleChallenge(challenge!, out var response)
        );
        var tamperedResponse = response!.ToArray();
        tamperedResponse[^1] ^= 0x01;
        Assert.Equal(
            ServerTokenHandshakeStatus.Ignored,
            rig.Server.ReceiveResponse(tamperedResponse, "203.0.113.9:5000", rig.NowUtc, 0, out _)
        );
        Assert.Equal(
            ServerTokenHandshakeStatus.Accepted,
            rig.Server.ReceiveResponse(response, "203.0.113.9:5000", rig.NowUtc, 0, out var accepted)
        );
        accepted?.Dispose();
    }

    [Fact]
    public void Records_never_print_key_or_token_material()
    {
        using var rig = new Rig();
        var text = rig.Client.ToString() + rig.Server.ToString() + rig.Issued.ToString();
        Assert.DoesNotContain(Convert.ToHexString(rig.Issued.Token.Span), text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(rig.Issued.TokenId.ToString("D"), text, StringComparison.OrdinalIgnoreCase);
    }
}
