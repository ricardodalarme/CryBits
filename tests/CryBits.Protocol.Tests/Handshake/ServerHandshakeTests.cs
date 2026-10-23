using CryBits.Protocol.Handshake;
using CryBits.Protocol.Messages;
using ProtocolErrorCode = CryBits.Protocol.Errors.ProtocolErrorCode;

namespace CryBits.Protocol.Tests.Handshake;

/// <summary>Server-side handshake transitions, rejections, and deadlines.</summary>
public sealed class ServerHandshakeTests
{
    public static TheoryData<ServerHandshakeState> PreActiveStates => new()
    {
        ServerHandshakeState.AwaitingClientHello,
        ServerHandshakeState.AwaitingAuthenticate,
        ServerHandshakeState.AwaitingSelectCharacter,
        ServerHandshakeState.AwaitingContentAck,
        ServerHandshakeState.AwaitingZoneReady,
    };

    [Fact]
    public void EveryEntryPoint_RejectsBeforeClientHello()
    {
        var entries = new (string Name, Func<ServerHandshake, HandshakeStep> Invoke)[]
        {
            ("AcceptAuthenticate", h => h.AcceptAuthenticate(HandshakeTestData.Credentials(), 0, 100)),
            ("SubmitAuthResult", h => h.SubmitAuthResult(HandshakeTestData.AuthSuccess(), 0, 100)),
            ("AcceptSelectCharacter", h => h.AcceptSelectCharacter(HandshakeTestData.Selection(), 0, 100)),
            ("AcknowledgeContent", h => h.AcknowledgeContent(0, 100)),
            ("AcceptZoneReady", h => h.AcceptZoneReady(HandshakeTestData.ZoneReady(), 0)),
            ("RequestSnapshot", h => h.RequestSnapshot()),
            ("RequestCommand", h => h.RequestCommand()),
        };

        foreach ((string name, Func<ServerHandshake, HandshakeStep> invoke) in entries)
        {
            ServerHandshake server = HandshakeTestData.NewServer();
            HandshakeStep step = invoke(server);

            Assert.True(step.IsRejected, name);
            Assert.Equal(ProtocolErrorCode.InvalidState, step.Error!.Value.Code);
            Assert.Equal(ServerHandshakeState.Closed, server.State);
        }
    }

    [Fact]
    public void AcceptClientHello_MajorMismatch_Rejects()
    {
        ServerHandshake server = HandshakeTestData.NewServer();

        HandshakeStep step = server.AcceptClientHello(
            HandshakeTestData.Hello(version: new ProtocolVersion(2, 0)),
            0,
            100);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.VersionMismatch, step.Error!.Value.Code);
        Assert.Equal(ServerHandshakeState.Closed, server.State);
        Assert.Equal(ProtocolErrorCode.VersionMismatch, server.Error!.Value.Code);
    }

    [Fact]
    public void AcceptClientHello_SchemaMismatch_RejectsWithBuildMismatch()
    {
        ServerHandshake server = HandshakeTestData.NewServer();

        HandshakeStep step = server.AcceptClientHello(
            HandshakeTestData.Hello(schemaHash: CryBits.Core.Hashing.ContentHash.FromUtf8("other build")),
            0,
            100);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.SchemaMismatch, step.Error!.Value.Code);
        Assert.Contains("build mismatch", step.Error!.Value.Detail, StringComparison.Ordinal);
        Assert.Equal(ServerHandshakeState.Closed, server.State);
    }

    [Fact]
    public void AcceptClientHello_MinorMismatch_IsAllowed()
    {
        ServerHandshake server = HandshakeTestData.NewServer();

        HandshakeStep step = server.AcceptClientHello(
            HandshakeTestData.Hello(version: new ProtocolVersion(1, 7)),
            0,
            100);

        Assert.Equal(HandshakeAction.SendServerHello, step.Action);
        Assert.Equal(ServerHandshakeState.AwaitingAuthenticate, server.State);
    }

    [Fact]
    public void AcceptClientHello_MissingRequiredCapability_Rejects()
    {
        ServerHandshake server = HandshakeTestData.NewServer(requiredCapabilities: 8);

        HandshakeStep step = server.AcceptClientHello(HandshakeTestData.Hello(capabilities: 4), 0, 100);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.VersionMismatch, step.Error!.Value.Code);
        Assert.Equal(ServerHandshakeState.Closed, server.State);
    }

    [Fact]
    public void AcceptClientHello_ExtraCapabilities_AreAllowed()
    {
        ServerHandshake server = HandshakeTestData.NewServer(requiredCapabilities: 8);

        HandshakeStep step = server.AcceptClientHello(
            HandshakeTestData.Hello(capabilities: 1 | 8 | 16),
            0,
            100);

        Assert.Equal(HandshakeAction.SendServerHello, step.Action);
        Assert.Equal(25ul, server.ClientCapabilities);
    }

    [Fact]
    public void AcceptClientHello_DeadlinePassed_RejectsWithTimeout()
    {
        ServerHandshake server = HandshakeTestData.NewServer(deadline: 10);

        HandshakeStep step = server.AcceptClientHello(HandshakeTestData.Hello(), 10, 100);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.Timeout, step.Error!.Value.Code);
        Assert.Equal(ServerHandshakeState.Closed, server.State);
    }

    [Fact]
    public void ClientHello_Twice_IsInvalid()
    {
        ServerHandshake server = HandshakeTestData.NewServerAt(ServerHandshakeState.AwaitingAuthenticate);

        HandshakeStep step = server.AcceptClientHello(HandshakeTestData.Hello(), 0, 100);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.InvalidState, step.Error!.Value.Code);
    }

    [Fact]
    public void AcceptAuthenticate_Twice_IsInvalid()
    {
        ServerHandshake server = HandshakeTestData.NewServerAt(ServerHandshakeState.AwaitingAuthenticate);
        Assert.Equal(
            HandshakeAction.ProcessAuthentication,
            server.AcceptAuthenticate(HandshakeTestData.Credentials(), 0, 100).Action);

        HandshakeStep step = server.AcceptAuthenticate(HandshakeTestData.Credentials(), 0, 100);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.InvalidState, step.Error!.Value.Code);
        Assert.Equal(ServerHandshakeState.Closed, server.State);
    }

    [Fact]
    public void SubmitAuthResult_WithoutAuthenticate_IsInvalid()
    {
        ServerHandshake server = HandshakeTestData.NewServerAt(ServerHandshakeState.AwaitingAuthenticate);

        HandshakeStep step = server.SubmitAuthResult(HandshakeTestData.AuthSuccess(), 0, 100);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.InvalidState, step.Error!.Value.Code);
    }

    [Fact]
    public void SubmitAuthResult_ServerRefusal_SendsResultAndCloses()
    {
        ServerHandshake server = HandshakeTestData.NewServerAt(ServerHandshakeState.AwaitingAuthenticate);
        server.AcceptAuthenticate(HandshakeTestData.Credentials(), 0, 100);

        HandshakeStep step = server.SubmitAuthResult(HandshakeTestData.AuthFailure(5), 0, 100);

        Assert.Equal(HandshakeAction.SendAuthResult, step.Action);
        Assert.False(step.IsRejected);
        Assert.Equal(ServerHandshakeState.Closed, server.State);
        Assert.True(server.IsClosed);
    }

    [Fact]
    public void AcceptSelectCharacter_CharacterNotOffered_Rejects()
    {
        ServerHandshake server = HandshakeTestData.NewServerAt(ServerHandshakeState.AwaitingSelectCharacter);

        HandshakeStep step = server.AcceptSelectCharacter(
            HandshakeTestData.Selection(HandshakeTestData.OtherCharacterId),
            0,
            100);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.CharacterNotFound, step.Error!.Value.Code);
        Assert.Equal(ServerHandshakeState.Closed, server.State);
    }

    [Fact]
    public void AcceptZoneReady_ContentRevisionDrift_Rejects()
    {
        ServerHandshake server = HandshakeTestData.NewServerAt(ServerHandshakeState.AwaitingZoneReady);
        var drifted = new ZoneReady(HandshakeTestData.ZoneId, Guid.Empty);

        HandshakeStep step = server.AcceptZoneReady(drifted, 0);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.ContentMismatch, step.Error!.Value.Code);
        Assert.Equal(ServerHandshakeState.Closed, server.State);
    }

    [Theory]
    [MemberData(nameof(PreActiveStates))]
    public void RequestSnapshot_BeforeZoneReady_RejectsAndCloses(ServerHandshakeState state)
    {
        ServerHandshake server = HandshakeTestData.NewServerAt(state);
        Assert.False(server.CanSendSnapshot);

        HandshakeStep step = server.RequestSnapshot();

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.InvalidState, step.Error!.Value.Code);
        Assert.Equal(ServerHandshakeState.Closed, server.State);
        Assert.False(server.CanSendSnapshot);
    }

    [Theory]
    [MemberData(nameof(PreActiveStates))]
    public void RequestCommand_BeforeActive_RejectsAndCloses(ServerHandshakeState state)
    {
        ServerHandshake server = HandshakeTestData.NewServerAt(state);
        Assert.False(server.CanAcceptCommand);

        HandshakeStep step = server.RequestCommand();

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.InvalidState, step.Error!.Value.Code);
        Assert.Equal(ServerHandshakeState.Closed, server.State);
    }

    [Fact]
    public void ActiveState_AllowsSnapshotsAndCommands()
    {
        ServerHandshake server = HandshakeTestData.NewServerAt(ServerHandshakeState.Active);

        Assert.True(server.CanSendSnapshot);
        Assert.True(server.CanAcceptCommand);
        Assert.Equal(HandshakeAction.None, server.RequestSnapshot().Action);
        Assert.Equal(HandshakeAction.None, server.RequestCommand().Action);
        Assert.Equal(ServerHandshakeState.Active, server.State);
    }

    [Fact]
    public void Close_IsIdempotentAndPreservesTheError()
    {
        ServerHandshake server = HandshakeTestData.NewServer();
        server.AcceptClientHello(HandshakeTestData.Hello(version: new ProtocolVersion(9, 0)), 0, 100);
        Assert.NotNull(server.Error);

        Assert.Equal(HandshakeStep.Continue, server.Close());
        Assert.Equal(HandshakeStep.Continue, server.Close());

        Assert.Equal(ServerHandshakeState.Closed, server.State);
        Assert.Equal(ProtocolErrorCode.VersionMismatch, server.Error!.Value.Code);
    }

    [Fact]
    public void CheckDeadline_AtDeadline_RejectsWithTimeout()
    {
        ServerHandshake server = HandshakeTestData.NewServer(deadline: 25);

        HandshakeStep step = server.CheckDeadline(26);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.Timeout, step.Error!.Value.Code);
    }

    [Fact]
    public void Constructor_RequiresSessionToken()
    {
        Assert.Throws<ArgumentException>(() => new ServerHandshake(new ServerHandshakeOptions(
            HandshakeTestData.Version,
            HandshakeTestData.SchemaHash,
            Guid.Empty,
            30,
            10,
            HandshakeTestData.ContentRevision,
            HandshakeTestData.ManifestHash,
            1,
            0,
            0)));
    }

    [Fact]
    public void Constructor_RequiresNonZeroRates()
    {
        Assert.Throws<ArgumentException>(() => new ServerHandshake(new ServerHandshakeOptions(
            HandshakeTestData.Version,
            HandshakeTestData.SchemaHash,
            HandshakeTestData.SessionToken,
            0,
            10,
            HandshakeTestData.ContentRevision,
            HandshakeTestData.ManifestHash,
            1,
            0,
            0)));
    }
}
