using System.Buffers;
using CryBits.Networking.Framing;
using CryBits.Networking.Handshake;
using CryBits.Networking.Messages;
using CryBits.Networking.Tests.Framing;

namespace CryBits.Networking.Tests.Handshake;

/// <summary>End-to-end handshake between the client and server machines.</summary>
public sealed class HandshakeRoundTripTests
{
    [Fact]
    public void HappyPath_ReachesActiveOnBothSides()
    {
        var client = HandshakeTestData.NewClient(requiredCapabilities: 2, capabilities: 1);
        var server = HandshakeTestData.NewServer(requiredCapabilities: 1, capabilities: 2);

        Assert.Equal(ClientHandshakeState.Connecting, client.State);
        Assert.Equal(HandshakeAction.SendClientHello, client.Begin().Action);
        Assert.Equal(ClientHandshakeState.AwaitingServerHello, client.State);

        // ClientHello round-trips through the wire before the server sees it.
        ClientHello hello = RoundTrip(client.CreateHello());
        HandshakeStep serverStep = server.AcceptClientHello(hello, 0, 100);
        Assert.Equal(HandshakeAction.SendServerHello, serverStep.Action);
        Assert.Equal(ServerHandshakeState.AwaitingAuthenticate, server.State);
        Assert.Equal(HandshakeTestData.ClientVersion, server.ClientVersion);
        Assert.Equal(1ul, server.ClientCapabilities);
        Assert.False(server.CanSendSnapshot);
        Assert.False(server.CanAcceptCommand);

        HandshakeStep clientStep = client.AcceptServerHello(RoundTrip(server.CreateServerHello()), 0, 100);
        Assert.Equal(HandshakeAction.None, clientStep.Action);
        Assert.Equal(ClientHandshakeState.Authenticating, client.State);
        Assert.Equal(HandshakeTestData.SessionToken, client.SessionToken);
        Assert.False(client.CanSendCommand);

        Authenticate credentials = HandshakeTestData.Credentials();
        Assert.Equal(HandshakeAction.SendAuthenticate, client.SubmitAuthenticate(credentials, 0, 100).Action);
        Assert.Equal(ClientHandshakeState.AwaitingAuthResult, client.State);
        Assert.False(client.CanSendCommand);

        HandshakeStep authStep = server.AcceptAuthenticate(RoundTrip(credentials), 0, 100);
        Assert.Equal(HandshakeAction.ProcessAuthentication, authStep.Action);
        Assert.Equal(ServerHandshakeState.AwaitingAuthenticate, server.State);
        Assert.False(server.CanSendSnapshot);

        AuthResult authResult = RoundTrip(HandshakeTestData.AuthSuccess());
        Assert.Equal(HandshakeAction.SendAuthResult, server.SubmitAuthResult(authResult, 0, 100).Action);
        Assert.Equal(ServerHandshakeState.AwaitingSelectCharacter, server.State);

        Assert.Equal(HandshakeAction.None, client.AcceptAuthResult(authResult, 0, 100).Action);
        Assert.Equal(ClientHandshakeState.SelectingCharacter, client.State);
        Assert.Equal(HandshakeTestData.AccountId, client.AccountId);
        Assert.Equal(HandshakeTestData.CharacterId, client.Characters.Span[0]);

        SelectCharacter selection = HandshakeTestData.Selection();
        Assert.Equal(HandshakeAction.SendSelectCharacter, client.SubmitSelectCharacter(selection, 0, 100).Action);
        Assert.Equal(ClientHandshakeState.AwaitingContentManifest, client.State);
        Assert.False(client.CanSendCommand);

        Assert.Equal(HandshakeAction.SendContentManifest, server.AcceptSelectCharacter(selection, 0, 100).Action);
        Assert.Equal(ServerHandshakeState.AwaitingContentAck, server.State);
        Assert.Equal(HandshakeTestData.CharacterId, server.SelectedCharacterId);
        Assert.False(server.CanSendSnapshot);

        ContentManifest manifest = RoundTrip(server.CreateContentManifest());
        Assert.Equal(HandshakeAction.None, client.AcceptContentManifest(manifest, 0, 100).Action);
        Assert.Equal(ClientHandshakeState.LoadingContent, client.State);
        Assert.Equal(HandshakeTestData.ContentRevision, client.ContentRevision);
        Assert.Equal(HandshakeTestData.ManifestHash, client.ManifestHash);

        Assert.Equal(HandshakeAction.None, server.AcknowledgeContent(0, 100).Action);
        Assert.Equal(ServerHandshakeState.AwaitingZoneReady, server.State);

        ZoneReady ready = RoundTrip(HandshakeTestData.ZoneReady());
        Assert.Equal(HandshakeAction.SendZoneReady, client.SubmitZoneReady(ready, 0, 100).Action);
        Assert.Equal(ClientHandshakeState.AwaitingZoneReady, client.State);
        Assert.True(client.CanReceiveSnapshot);
        Assert.False(client.CanSendCommand);

        // The server does not produce zone data before it receives ZoneReady.
        Assert.False(server.CanSendSnapshot);
        Assert.Equal(HandshakeAction.Completed, server.AcceptZoneReady(ready, 0).Action);
        Assert.Equal(ServerHandshakeState.Active, server.State);
        Assert.True(server.CanSendSnapshot);
        Assert.True(server.CanAcceptCommand);
        Assert.Equal(HandshakeAction.None, server.RequestSnapshot().Action);
        Assert.Equal(HandshakeAction.None, server.RequestCommand().Action);

        Assert.Equal(HandshakeAction.Completed, client.AcceptZoneData(0).Action);
        Assert.Equal(ClientHandshakeState.Active, client.State);
        Assert.True(client.CanSendCommand);
        Assert.Equal(HandshakeAction.None, client.RequestCommand().Action);

        Assert.Equal(HandshakeStep.Continue, client.Close());
        Assert.Equal(HandshakeStep.Continue, server.Close());
        Assert.Equal(ClientHandshakeState.Closed, client.State);
        Assert.Equal(ServerHandshakeState.Closed, server.State);
    }

    [Fact]
    public void HappyPath_ContentRevisionMismatchIsAllowed()
    {
        var client = HandshakeTestData.NewClient(
            contentRevision: new Guid("ffffffff-ffff-ffff-ffff-ffffffffffff"));
        var server = HandshakeTestData.NewServer();

        Assert.Equal(HandshakeAction.SendClientHello, client.Begin().Action);
        Assert.Equal(HandshakeAction.SendServerHello, server.AcceptClientHello(client.CreateHello(), 0, 100).Action);
        Assert.Equal(new Guid("ffffffff-ffff-ffff-ffff-ffffffffffff"), server.ClientContentRevision);
        Assert.Equal(ServerHandshakeState.AwaitingAuthenticate, server.State);
    }

    [Fact]
    public void FramesCarryHandshakeMessagesOnSchemaChannels()
    {
        var client = HandshakeTestData.NewClient();
        client.Begin();

        ClientHello hello = client.CreateHello();
        var writer = new System.Buffers.ArrayBufferWriter<byte>();
        hello.WriteTo(writer);
        byte[] payload = writer.WrittenSpan.ToArray();

        FrameHeader header = FrameCodec.CreateHeader(
            MessageIds.ClientHello,
            FrameFlags.ResponseRequired,
            MessageChannel.Control,
            0,
            payload);
        byte[] frame = FrameTestData.EncodeStream(header, payload);

        FrameReadResult decoded = FrameCodec.Read(FrameTestData.Sequence(frame));
        Assert.True(decoded.Success, decoded.Error?.ToString());

        ClientHello received = RoundTrip(decoded.Payload.ToArray());
        Assert.Equal(hello.Version, received.Version);
        Assert.Equal(hello.ContractHash, received.ContractHash);
    }

    private static ClientHello RoundTrip(ClientHello value)
    {
        var writer = new System.Buffers.ArrayBufferWriter<byte>();
        value.WriteTo(writer);
        return ClientHello.ReadFrom(writer.WrittenSpan);
    }

    private static ServerHello RoundTrip(ServerHello value)
    {
        var writer = new System.Buffers.ArrayBufferWriter<byte>();
        value.WriteTo(writer);
        return ServerHello.ReadFrom(writer.WrittenSpan);
    }

    private static Authenticate RoundTrip(Authenticate value)
    {
        var writer = new System.Buffers.ArrayBufferWriter<byte>();
        value.WriteTo(writer);
        return Authenticate.ReadFrom(writer.WrittenSpan);
    }

    private static AuthResult RoundTrip(AuthResult value)
    {
        var writer = new System.Buffers.ArrayBufferWriter<byte>();
        value.WriteTo(writer);
        return AuthResult.ReadFrom(writer.WrittenSpan);
    }

    private static SelectCharacter RoundTrip(SelectCharacter value)
    {
        var writer = new System.Buffers.ArrayBufferWriter<byte>();
        value.WriteTo(writer);
        return SelectCharacter.ReadFrom(writer.WrittenSpan);
    }

    private static ContentManifest RoundTrip(ContentManifest value)
    {
        var writer = new System.Buffers.ArrayBufferWriter<byte>();
        value.WriteTo(writer);
        return ContentManifest.ReadFrom(writer.WrittenSpan);
    }

    private static ZoneReady RoundTrip(ZoneReady value)
    {
        var writer = new System.Buffers.ArrayBufferWriter<byte>();
        value.WriteTo(writer);
        return ZoneReady.ReadFrom(writer.WrittenSpan);
    }

    private static ClientHello RoundTrip(ReadOnlySpan<byte> payload)
    {
        return ClientHello.ReadFrom(payload);
    }
}
