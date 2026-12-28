using System.Buffers.Binary;
using System.Security.Authentication;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Security;

namespace CryBits.Networking.Tests.Security;

public sealed class SecureChannelTests
{
    private static readonly byte[] ClientSendKey = [.. Enumerable.Repeat((byte)0xA1, 32)];
    private static readonly byte[] ServerSendKey = [.. Enumerable.Repeat((byte)0xB2, 32)];

    private static (
        SecureSessionChannel Client,
        SecureSessionChannel Server,
        DuplexChannel ClientInner,
        DuplexChannel ServerInner
    ) Pair(SecureChannelOptions? options = null)
    {
        (var clientInner, var serverInner) = DuplexChannel.Pair();
        return (
            new SecureSessionChannel(clientInner, ClientSendKey, ServerSendKey, claims: null, options: options),
            new SecureSessionChannel(serverInner, ServerSendKey, ClientSendKey, claims: null, options: options),
            clientInner,
            serverInner
        );
    }

    [Theory]
    [InlineData(ChannelKind.Control, DeliveryMode.ReliableOrdered)]
    [InlineData(ChannelKind.Commands, DeliveryMode.ReliableUnordered)]
    [InlineData(ChannelKind.Bulk, DeliveryMode.ReliableOrdered)]
    [InlineData(ChannelKind.Snapshots, DeliveryMode.Unreliable)]
    [InlineData(ChannelKind.Snapshots, DeliveryMode.UnreliableSequenced)]
    public async Task Every_channel_and_delivery_round_trips_and_hides_the_plaintext(
        ChannelKind channel,
        DeliveryMode delivery
    )
    {
        var (client, server, clientInner, _) = Pair();
        await using var _1 = client;
        await using var _2 = server;
        var payload = "player-one says: meet at the north gate"u8.ToArray();

        await client.SendAsync(payload, new SendOptions(channel, delivery), CancellationToken.None);
        var received = await server.ReceiveAsync(CancellationToken.None);

        Assert.True(received.Success);
        Assert.Equal(channel, received.Channel);
        Assert.Equal(payload, received.Payload.ToArray());
        Assert.Single(clientInner.Sent);
        Assert.Equal(SecurePayloadCipher.Overhead, clientInner.Sent[0].Payload.Length - payload.Length);
        Assert.DoesNotContain(
            "north gate",
            System.Text.Encoding.ASCII.GetString(clientInner.Sent[0].Payload),
            StringComparison.Ordinal
        );
        Assert.Equal(SecurePayloadCipher.EnvelopeHeaderByte, clientInner.Sent[0].Payload[0]);
    }

    [Fact]
    public async Task A_payload_that_arrives_as_the_session_closes_ends_the_receive_without_an_error()
    {
        var (client, server, _, _) = Pair();
        await using var _1 = client;
        await using var _2 = server;
        await client.SendAsync(
            "late"u8.ToArray(),
            new SendOptions(ChannelKind.Commands, DeliveryMode.ReliableOrdered),
            CancellationToken.None
        );

        await server.CloseAsync(TransportCloseReason.Normal);
        var received = await server.ReceiveAsync(CancellationToken.None);

        Assert.False(received.Success);
    }

    [Fact]
    public async Task Wrong_key_or_altered_channel_is_dropped_and_the_window_does_not_advance()
    {
        (var clientInner, var serverInner) = DuplexChannel.Pair();
        await using var client = new SecureSessionChannel(clientInner, ClientSendKey, ServerSendKey);
        await using var server = new SecureSessionChannel(serverInner, ServerSendKey, ClientSendKey);

        await client.SendAsync(
            "first"u8.ToArray(),
            new SendOptions(ChannelKind.Commands, DeliveryMode.ReliableOrdered),
            CancellationToken.None
        );
        Assert.Equal("first"u8.ToArray(), (await server.ReceiveAsync(CancellationToken.None)).Payload.ToArray());

        // A record sealed with the wrong key is dropped without a reply.
        byte[] wrongKey = [.. Enumerable.Repeat((byte)0x77, 32)];
        using (var cipher = new SecurePayloadCipher(wrongKey))
        {
            var forged = new byte["forged"u8.Length + SecurePayloadCipher.Overhead];
            cipher.Seal(0, ChannelKind.Commands, "forged"u8, forged);
            clientInner.InjectToPeer(ChannelKind.Commands, forged);
        }

        // An envelope sealed for one channel but delivered on another fails the associated-data check.
        using (var cipher = new SecurePayloadCipher(ClientSendKey))
        {
            var second = new byte["second"u8.Length + SecurePayloadCipher.Overhead];
            cipher.Seal(1, ChannelKind.Snapshots, "second"u8, second);
            clientInner.InjectToPeer(ChannelKind.Commands, second);
        }

        await client.SendAsync(
            "third"u8.ToArray(),
            new SendOptions(ChannelKind.Snapshots, DeliveryMode.Unreliable),
            CancellationToken.None
        );
        var next = await server.ReceiveAsync(CancellationToken.None);
        Assert.True(next.Success);
        Assert.Equal("third"u8.ToArray(), next.Payload.ToArray());

        // The genuine record on its real channel still arrives when re-sent with a fresh sequence.
        await client.SendAsync(
            "fourth"u8.ToArray(),
            new SendOptions(ChannelKind.Snapshots, DeliveryMode.Unreliable),
            CancellationToken.None
        );
        var last = await server.ReceiveAsync(CancellationToken.None);
        Assert.True(last.Success);
        Assert.Equal("fourth"u8.ToArray(), last.Payload.ToArray());
    }

    [Fact]
    public async Task Tampered_or_wrong_key_envelopes_are_dropped_and_genuine_following_payload_arrives()
    {
        (var clientInner, var serverInner) = DuplexChannel.Pair();
        await using var client = new SecureSessionChannel(clientInner, ClientSendKey, ServerSendKey);
        await using var server = new SecureSessionChannel(serverInner, ServerSendKey, ClientSendKey);

        await client.SendAsync(
            "one"u8.ToArray(),
            new SendOptions(ChannelKind.Control, DeliveryMode.ReliableOrdered),
            CancellationToken.None
        );
        var envelope = clientInner.Sent[^1].Payload;
        byte[] tampered = [.. envelope];
        tampered[^1] ^= 0x40;

        // Delivering the tampered copy first must drop it without marking sequence zero received.
        clientInner.InjectToPeer(ChannelKind.Control, tampered);
        clientInner.InjectToPeer(ChannelKind.Control, envelope);
        var received = await server.ReceiveAsync(CancellationToken.None);
        Assert.True(received.Success);
        Assert.Equal("one"u8.ToArray(), received.Payload.ToArray());

        // Replaying the exact same envelope is dropped; a new payload still arrives.
        clientInner.InjectToPeer(ChannelKind.Control, envelope);
        await client.SendAsync(
            "two"u8.ToArray(),
            new SendOptions(ChannelKind.Control, DeliveryMode.ReliableOrdered),
            CancellationToken.None
        );
        var second = await server.ReceiveAsync(CancellationToken.None);
        Assert.True(second.Success);
        Assert.Equal("two"u8.ToArray(), second.Payload.ToArray());
    }

    [Fact]
    public void Every_system_offers_tls_1_2_and_1_3()
    {
        Assert.Equal(SslProtocols.Tls12 | SslProtocols.Tls13, LoginTlsProtocol.EnabledProtocols);
        Assert.True(LoginTlsProtocol.IsAcceptable(SslProtocols.Tls12));
        Assert.True(LoginTlsProtocol.IsAcceptable(SslProtocols.Tls13));
#pragma warning disable SYSLIB0039, CA5397 // The old version is named only to show it is refused.
        Assert.False(LoginTlsProtocol.IsAcceptable(SslProtocols.Tls11));
#pragma warning restore SYSLIB0039, CA5397
    }

    [Fact]
    public async Task A_reliable_frame_overtaken_on_other_channels_still_arrives()
    {
        (var clientInner, var serverInner) = DuplexChannel.Pair();
        await using var client = new SecureSessionChannel(clientInner, ClientSendKey, ServerSendKey);
        await using var server = new SecureSessionChannel(serverInner, ServerSendKey, ClientSendKey);
        using var cipher = new SecurePayloadCipher(ClientSendKey);
        byte[] Sealed(ulong sequence, ChannelKind channel)
        {
            var envelope = new byte[1 + SecurePayloadCipher.Overhead];
            cipher.Seal(sequence, channel, [(byte)sequence], envelope);
            return envelope;
        }

        for (ulong sequence = 1; sequence <= ReplayWindow.WindowSize + 88; sequence++)
        {
            clientInner.InjectToPeer(ChannelKind.Movement, Sealed(sequence, ChannelKind.Movement));
        }

        clientInner.InjectToPeer(ChannelKind.Commands, Sealed(0, ChannelKind.Commands));

        for (var frame = 0; frame < ReplayWindow.WindowSize + 88; frame++)
        {
            Assert.Equal(ChannelKind.Movement, (await server.ReceiveAsync(CancellationToken.None)).Channel);
        }

        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Assert.Equal(ChannelKind.Commands, (await server.ReceiveAsync(limit.Token)).Channel);
    }

    [Fact]
    public async Task Concurrent_sends_across_all_channels_reserve_unique_sequences_and_nonces()
    {
        (var clientInner, var serverInner) = DuplexChannel.Pair();
        await using var client = new SecureSessionChannel(clientInner, ClientSendKey, ServerSendKey);
        await using var server = new SecureSessionChannel(serverInner, ServerSendKey, ClientSendKey);
        const int Count = 200;

        var sends = Enumerable
            .Range(0, Count)
            .Select(index =>
                Task.Run(async () =>
                {
                    var payload = new byte[8];
                    BinaryPrimitives.WriteInt32LittleEndian(payload, index);
                    var channel = (ChannelKind)(index % 4);
                    await client.SendAsync(
                        payload,
                        new SendOptions(channel, DeliveryMode.Unreliable),
                        CancellationToken.None
                    );
                })
            )
            .ToArray();
        await Task.WhenAll(sends);

        Assert.Equal(Count, clientInner.Sent.Count);
        var sequences = new HashSet<ulong>();
        foreach ((var _, var payload) in clientInner.Sent)
        {
            Assert.Equal(SecurePayloadCipher.EnvelopeHeaderByte, payload[0]);
            var sequence = BinaryPrimitives.ReadUInt64LittleEndian(payload.AsSpan(1));
            Assert.NotEqual(ulong.MaxValue, sequence);
            Assert.True(sequences.Add(sequence), $"sequence {sequence} was reused");
        }

        Assert.Equal(Count, sequences.Count);
        Assert.Equal(0ul, sequences.Min());
        Assert.Equal((ulong)(Count - 1), sequences.Max());

        var values = new bool[Count];
        for (var index = 0; index < Count; index++)
        {
            var received = await server.ReceiveAsync(CancellationToken.None);
            Assert.True(received.Success);
            var value = BinaryPrimitives.ReadInt32LittleEndian(received.Payload.Span);
            Assert.InRange(value, 0, Count - 1);
            Assert.False(values[value], $"value {value} arrived twice");
            values[value] = true;
        }

        Assert.All(values, Assert.True);
    }

    [Fact]
    public async Task Frame_and_byte_limits_refuse_at_the_exact_boundary_and_close_with_KeyLimit()
    {
        (var clientInner, var serverInner) = DuplexChannel.Pair();
        await using var client = new SecureSessionChannel(
            clientInner,
            ClientSendKey,
            ServerSendKey,
            options: new SecureChannelOptions { FrameLimit = 3, ByteLimit = 100 }
        );
        await using var server = new SecureSessionChannel(serverInner, ServerSendKey, ClientSendKey);
        var payload = "abcd"u8.ToArray();

        await client.SendAsync(
            payload,
            new SendOptions(ChannelKind.Commands, DeliveryMode.ReliableOrdered),
            CancellationToken.None
        );
        await client.SendAsync(
            payload,
            new SendOptions(ChannelKind.Commands, DeliveryMode.ReliableOrdered),
            CancellationToken.None
        );
        // Reserving a third frame reaches the frame limit: refused and closed.
        var frameError = await Assert.ThrowsAsync<TransportException>(async () =>
            await client.SendAsync(
                payload,
                new SendOptions(ChannelKind.Commands, DeliveryMode.ReliableOrdered),
                CancellationToken.None
            )
        );
        Assert.Equal(TransportErrorCode.Closed, frameError.TransportErrorValue.Code);
        Assert.Equal(TransportCloseReason.KeyLimit, client.CloseReason);

        (var clientInner2, var serverInner2) = DuplexChannel.Pair();
        await using var byteClient = new SecureSessionChannel(
            clientInner2,
            ClientSendKey,
            ServerSendKey,
            options: new SecureChannelOptions { FrameLimit = 100, ByteLimit = 10 }
        );
        await using var byteServer = new SecureSessionChannel(serverInner2, ServerSendKey, ClientSendKey);

        await byteClient.SendAsync(
            payload,
            new SendOptions(ChannelKind.Commands, DeliveryMode.ReliableOrdered),
            CancellationToken.None
        );
        await byteClient.SendAsync(
            payload,
            new SendOptions(ChannelKind.Commands, DeliveryMode.ReliableOrdered),
            CancellationToken.None
        );
        var byteError = await Assert.ThrowsAsync<TransportException>(async () =>
            await byteClient.SendAsync(
                payload,
                new SendOptions(ChannelKind.Commands, DeliveryMode.ReliableOrdered),
                CancellationToken.None
            )
        );
        Assert.Equal(TransportCloseReason.KeyLimit, byteClient.CloseReason);
        Assert.Equal(TransportErrorCode.Closed, byteError.TransportErrorValue.Code);
    }

    [Fact]
    public async Task Expired_key_age_refuses_to_send_and_closes()
    {
        long now = 0;
        (var clientInner, var serverInner) = DuplexChannel.Pair();
        await using var client = new SecureSessionChannel(
            clientInner,
            ClientSendKey,
            ServerSendKey,
            options: new SecureChannelOptions
            {
                MonotonicMilliseconds = () => now,
                StartMonotonicMilliseconds = 0,
                KeyAgeLimit = TimeSpan.FromMilliseconds(100),
            }
        );
        await using var server = new SecureSessionChannel(serverInner, ServerSendKey, ClientSendKey);

        await client.SendAsync(
            "ok"u8.ToArray(),
            new SendOptions(ChannelKind.Control, DeliveryMode.ReliableOrdered),
            CancellationToken.None
        );
        now = 99;
        await client.SendAsync(
            "ok"u8.ToArray(),
            new SendOptions(ChannelKind.Control, DeliveryMode.ReliableOrdered),
            CancellationToken.None
        );
        now = 100;

        var error = await Assert.ThrowsAsync<TransportException>(async () =>
            await client.SendAsync(
                "late"u8.ToArray(),
                new SendOptions(ChannelKind.Control, DeliveryMode.ReliableOrdered),
                CancellationToken.None
            )
        );
        Assert.Equal(TransportErrorCode.Closed, error.TransportErrorValue.Code);
        Assert.Equal(TransportCloseReason.KeyLimit, client.CloseReason);
    }

    [Fact]
    public async Task Authentication_failures_close_the_session_at_the_threshold()
    {
        long now = 0;
        (var clientInner, var serverInner) = DuplexChannel.Pair();
        await using var wrongClient = new SecureSessionChannel(clientInner, ClientSendKey, ServerSendKey);
        var options = new SecureChannelOptions
        {
            MaxAuthenticationFailures = 3,
            AuthenticationFailureWindow = TimeSpan.FromSeconds(10),
            MonotonicMilliseconds = () => now,
            StartMonotonicMilliseconds = 0,
        };
        await using var server = new SecureSessionChannel(serverInner, ServerSendKey, ServerSendKey, options: options);

        for (var round = 0; round < 3; round++)
        {
            await wrongClient.SendAsync(
                "bad"u8.ToArray(),
                new SendOptions(ChannelKind.Control, DeliveryMode.ReliableOrdered),
                CancellationToken.None
            );
        }

        var result = await server.ReceiveAsync(CancellationToken.None);
        Assert.False(result.Success);
        Assert.Equal(TransportCloseReason.SecurityViolation, server.CloseReason);
    }

    [Fact]
    public async Task Random_envelopes_are_dropped_without_throwing_and_a_valid_payload_still_arrives()
    {
        (var clientInner, var serverInner) = DuplexChannel.Pair();
        await using var client = new SecureSessionChannel(clientInner, ClientSendKey, ServerSendKey);
        await using var server = new SecureSessionChannel(serverInner, ServerSendKey, ClientSendKey);
        var random = new Random(12345);

        for (var index = 0; index < 10; index++)
        {
            var noise = new byte[random.Next(0, 60)];
            random.NextBytes(noise);
            clientInner.InjectToPeer((ChannelKind)(index % 4), noise);
        }

        clientInner.InjectToPeer(ChannelKind.Snapshots, []);
        await client.SendAsync(
            "alive"u8.ToArray(),
            new SendOptions(ChannelKind.Snapshots, DeliveryMode.Unreliable),
            CancellationToken.None
        );
        var received = await server.ReceiveAsync(CancellationToken.None);
        Assert.True(received.Success);
        Assert.Equal("alive"u8.ToArray(), received.Payload.ToArray());
    }

    [Fact]
    public Task Replay_window_boundaries_accept_in_window_and_refuse_outside_and_overflow()
    {
        var window = new ReplayWindow();
        Assert.True(window.CanAccept(0));
        Assert.False(window.CanAccept(ulong.MaxValue));
        Assert.True(window.Commit(0));
        Assert.False(window.Commit(0));
        Assert.False(window.CanAccept(0));
        Assert.True(window.Commit(5));
        Assert.True(window.Commit(4));
        Assert.True(window.CanAccept(3));
        Assert.False(window.CanAccept(0));
        Assert.False(window.CanAccept(ulong.MaxValue));

        // A jump of exactly 512 leaves the oldest sequence outside the window.
        window.Reset();
        Assert.True(window.Commit(1000));
        Assert.True(window.CanAccept(489));
        Assert.False(window.CanAccept(488));
        Assert.True(window.Commit(1512));
        Assert.False(window.CanAccept(1000));
        Assert.True(window.CanAccept(1001));
        Assert.True(window.Commit(1001));

        // A jump larger than the window clears the bitmap without overflow.
        window.Reset();
        Assert.True(window.Commit(ulong.MaxValue - 10));
        Assert.True(window.CanAccept(ulong.MaxValue - 11));
        Assert.False(window.Commit(ulong.MaxValue));
        Assert.False(window.Commit(7));
        Assert.True(window.CanAccept(ulong.MaxValue - 521));
        Assert.False(window.CanAccept(ulong.MaxValue - 522));
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Closed_channel_refuses_sends_and_is_idempotent()
    {
        (var clientInner, var serverInner) = DuplexChannel.Pair();
        var client = new SecureSessionChannel(clientInner, ClientSendKey, ServerSendKey);
        await using var server = new SecureSessionChannel(serverInner, ServerSendKey, ClientSendKey);

        await client.CloseAsync(TransportCloseReason.Normal);
        await client.CloseAsync(TransportCloseReason.Normal);
        await client.DisposeAsync();
        Assert.Equal(TransportCloseReason.Normal, client.CloseReason);

        var error = await Assert.ThrowsAsync<TransportException>(async () =>
            await client.SendAsync(
                "x"u8.ToArray(),
                new SendOptions(ChannelKind.Control, DeliveryMode.ReliableOrdered),
                CancellationToken.None
            )
        );
        Assert.Equal(TransportErrorCode.Closed, error.TransportErrorValue.Code);
    }
}
