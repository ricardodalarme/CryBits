using CryBits.Protocol.Handshake;
using CryBits.Protocol.Messages;
using ProtocolError = CryBits.Protocol.Errors.ProtocolError;
using ProtocolErrorCode = CryBits.Protocol.Errors.ProtocolErrorCode;

namespace CryBits.Protocol.Tests.Handshake;

/// <summary>Client-side handshake transitions, rejections, and deadlines.</summary>
public sealed class ClientHandshakeTests
{
    [Fact]
    public void EveryEntryPoint_RejectsWhileConnecting()
    {
        var entries = new (string Name, Func<ClientHandshake, HandshakeStep> Invoke)[]
        {
            ("AcceptServerHello", h => h.AcceptServerHello(HandshakeTestData.ServerHello(), 0, 100)),
            ("SubmitAuthenticate", h => h.SubmitAuthenticate(HandshakeTestData.Credentials(), 0, 100)),
            ("AcceptAuthResult", h => h.AcceptAuthResult(HandshakeTestData.AuthSuccess(), 0, 100)),
            ("SubmitSelectCharacter", h => h.SubmitSelectCharacter(HandshakeTestData.Selection(), 0, 100)),
            ("AcceptContentManifest", h => h.AcceptContentManifest(new ContentManifest(HandshakeTestData.ContentRevision, 1, HandshakeTestData.ManifestHash), 0, 100)),
            ("SubmitZoneReady", h => h.SubmitZoneReady(HandshakeTestData.ZoneReady(), 0, 100)),
            ("AcceptZoneData", h => h.AcceptZoneData(0)),
            ("RequestCommand", h => h.RequestCommand()),
        };

        foreach ((string name, Func<ClientHandshake, HandshakeStep> invoke) in entries)
        {
            ClientHandshake client = HandshakeTestData.NewClient();
            HandshakeStep step = invoke(client);

            Assert.True(step.IsRejected, name);
            Assert.Equal(ProtocolErrorCode.InvalidState, step.Error!.Value.Code);
            Assert.Equal(ClientHandshakeState.Closed, client.State);
            Assert.Equal(ProtocolErrorCode.InvalidState, client.Error!.Value.Code);
        }
    }

    [Fact]
    public void Begin_Twice_IsInvalid()
    {
        ClientHandshake client = HandshakeTestData.NewClient();
        Assert.Equal(HandshakeAction.SendClientHello, client.Begin().Action);

        HandshakeStep step = client.Begin();

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.InvalidState, step.Error!.Value.Code);
        Assert.Equal(ClientHandshakeState.Closed, client.State);
    }

    [Fact]
    public void Close_IsIdempotent()
    {
        ClientHandshake client = HandshakeTestData.NewClientAt(ClientHandshakeState.Active);

        Assert.Equal(HandshakeStep.Continue, client.Close());
        Assert.Null(client.Error);
        Assert.Equal(HandshakeStep.Continue, client.Close());
        Assert.Null(client.Error);
        Assert.Equal(ClientHandshakeState.Closed, client.State);
    }

    [Fact]
    public void MessageAfterClose_PreservesTheFirstError()
    {
        ClientHandshake client = HandshakeTestData.NewClientAt(ClientHandshakeState.AwaitingServerHello);
        HandshakeStep invalid = client.AcceptAuthResult(HandshakeTestData.AuthSuccess(), 0, 100);
        Assert.True(invalid.IsRejected);
        Assert.Equal(ProtocolErrorCode.InvalidState, invalid.Error!.Value.Code);
        ProtocolError first = client.Error!.Value;

        HandshakeStep afterClose = client.AcceptServerHello(HandshakeTestData.ServerHello(), 0, 100);

        Assert.True(afterClose.IsRejected);
        Assert.Equal(first, afterClose.Error!.Value);
        Assert.Equal(ClientHandshakeState.Closed, client.State);
        Assert.Equal(first, client.Error!.Value);
    }

    [Fact]
    public void AcceptServerHello_MissingRequiredCapability_Rejects()
    {
        ClientHandshake client = HandshakeTestData.NewClient(requiredCapabilities: 2);
        client.Begin();

        HandshakeStep step = client.AcceptServerHello(HandshakeTestData.ServerHello(capabilities: 0), 0, 100);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.VersionMismatch, step.Error!.Value.Code);
        Assert.Equal(ClientHandshakeState.Closed, client.State);
    }

    [Fact]
    public void AcceptServerHello_RequiredCapabilityPresent_Accepts()
    {
        ClientHandshake client = HandshakeTestData.NewClient(requiredCapabilities: 4);
        client.Begin();

        HandshakeStep step = client.AcceptServerHello(HandshakeTestData.ServerHello(capabilities: 4), 0, 100);

        Assert.Equal(HandshakeAction.None, step.Action);
        Assert.Equal(ClientHandshakeState.Authenticating, client.State);
        Assert.Equal(4ul, client.ServerCapabilities);
    }

    [Fact]
    public void AcceptServerHello_DeadlinePassed_RejectsWithTimeout()
    {
        ClientHandshake client = HandshakeTestData.NewClient(deadline: 50);
        client.Begin();

        HandshakeStep step = client.AcceptServerHello(HandshakeTestData.ServerHello(), 50, 100);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.Timeout, step.Error!.Value.Code);
        Assert.Equal(ClientHandshakeState.Closed, client.State);
    }

    [Fact]
    public void SubmitAuthenticate_EmptyPassword_RejectsWithAuthFailed()
    {
        ClientHandshake client = HandshakeTestData.NewClientAt(ClientHandshakeState.Authenticating);

        HandshakeStep step = client.SubmitAuthenticate(HandshakeTestData.Credentials(password: string.Empty), 0, 100);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.AuthFailed, step.Error!.Value.Code);
        Assert.Equal(ClientHandshakeState.Closed, client.State);
    }

    [Fact]
    public void SubmitAuthenticate_EmptyNonce_RejectsWithAuthFailed()
    {
        ClientHandshake client = HandshakeTestData.NewClientAt(ClientHandshakeState.Authenticating);

        HandshakeStep step = client.SubmitAuthenticate(
            new Authenticate("player-one", "secret", Guid.Empty),
            0,
            100);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.AuthFailed, step.Error!.Value.Code);
    }

    [Fact]
    public void AcceptAuthResult_ServerRefusal_RejectsWithAuthFailed()
    {
        ClientHandshake client = HandshakeTestData.NewClientAt(ClientHandshakeState.AwaitingAuthResult);

        HandshakeStep step = client.AcceptAuthResult(HandshakeTestData.AuthFailure(7), 0, 100);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.AuthFailed, step.Error!.Value.Code);
        Assert.Equal(ClientHandshakeState.Closed, client.State);
    }

    [Fact]
    public void AcceptAuthResult_WrongCharacterSlots_RejectsInternal()
    {
        ClientHandshake client = HandshakeTestData.NewClientAt(ClientHandshakeState.AwaitingAuthResult);
        var wrong = new AuthResult(HandshakeTestData.AccountId, new CharacterSummary[7], 0);

        HandshakeStep step = client.AcceptAuthResult(wrong, 0, 100);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.Internal, step.Error!.Value.Code);
    }

    [Fact]
    public void SubmitSelectCharacter_CharacterNotOffered_Rejects()
    {
        ClientHandshake client = HandshakeTestData.NewClientAt(ClientHandshakeState.SelectingCharacter);

        HandshakeStep step = client.SubmitSelectCharacter(
            HandshakeTestData.Selection(HandshakeTestData.OtherCharacterId),
            0,
            100);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.CharacterNotFound, step.Error!.Value.Code);
        Assert.Equal(ClientHandshakeState.Closed, client.State);
    }

    [Fact]
    public void SubmitSelectCharacter_EmptyCharacter_Rejects()
    {
        ClientHandshake client = HandshakeTestData.NewClientAt(ClientHandshakeState.SelectingCharacter);

        HandshakeStep step = client.SubmitSelectCharacter(HandshakeTestData.Selection(Guid.Empty), 0, 100);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.CharacterNotFound, step.Error!.Value.Code);
    }

    [Fact]
    public void SubmitZoneReady_ContentRevisionDrift_Rejects()
    {
        ClientHandshake client = HandshakeTestData.NewClientAt(ClientHandshakeState.LoadingContent);
        var drifted = new ZoneReady(
            HandshakeTestData.ZoneId,
            new Guid("ffffffff-ffff-ffff-ffff-ffffffffffff"));

        HandshakeStep step = client.SubmitZoneReady(drifted, 0, 100);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.ContentMismatch, step.Error!.Value.Code);
        Assert.Equal(ClientHandshakeState.Closed, client.State);
    }

    [Fact]
    public void RequestCommand_BeforeActive_RejectsAndCloses()
    {
        ClientHandshake client = HandshakeTestData.NewClientAt(ClientHandshakeState.AwaitingZoneReady);

        HandshakeStep step = client.RequestCommand();

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.InvalidState, step.Error!.Value.Code);
        Assert.Equal(ClientHandshakeState.Closed, client.State);
    }

    [Fact]
    public void CanReceiveSnapshot_OnlyAfterZoneReadyIsSent()
    {
        Assert.False(HandshakeTestData.NewClientAt(ClientHandshakeState.LoadingContent).CanReceiveSnapshot);
        Assert.True(HandshakeTestData.NewClientAt(ClientHandshakeState.AwaitingZoneReady).CanReceiveSnapshot);
        Assert.True(HandshakeTestData.NewClientAt(ClientHandshakeState.Active).CanReceiveSnapshot);
    }

    [Fact]
    public void CheckDeadline_WithoutDeadline_NeverExpires()
    {
        ClientHandshake client = HandshakeTestData.NewClientAt(ClientHandshakeState.AwaitingServerHello);

        Assert.False(client.IsExpired(long.MaxValue));
        Assert.Equal(HandshakeStep.Continue, client.CheckDeadline(long.MaxValue));
    }

    [Fact]
    public void CheckDeadline_AtDeadline_RejectsWithTimeout()
    {
        ClientHandshake client = HandshakeTestData.NewClient(deadline: 500);
        client.Begin();

        Assert.True(client.IsExpired(500));
        HandshakeStep step = client.CheckDeadline(500);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.Timeout, step.Error!.Value.Code);
        Assert.Equal(ClientHandshakeState.Closed, client.State);
    }

    [Fact]
    public void Constructor_RequiresClientVersion()
    {
        Assert.Throws<ArgumentException>(() => new ClientHandshake(new ClientHandshakeOptions(
            HandshakeTestData.Version,
            HandshakeTestData.SchemaHash,
            string.Empty,
            HandshakeTestData.ContentRevision,
            0)));
    }
}
