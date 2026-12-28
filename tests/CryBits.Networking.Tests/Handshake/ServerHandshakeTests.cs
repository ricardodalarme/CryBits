using CryBits.Networking.Errors;
using CryBits.Networking.Handshake;
using CryBits.Networking.Messages;

namespace CryBits.Networking.Tests.Handshake;

/// <summary>Server-side handshake transitions, rejections, and deadlines.</summary>
public sealed class ServerHandshakeTests
{
    public static TheoryData<ServerHandshakeState> PreActiveStates =>
        [
            ServerHandshakeState.AwaitingClientHello,
            ServerHandshakeState.AwaitingAuthResult,
            ServerHandshakeState.AwaitingSelectCharacter,
            ServerHandshakeState.AwaitingContentAck,
            ServerHandshakeState.AwaitingZoneReady,
        ];

    [Fact]
    public void EveryEntryPoint_RejectsBeforeClientHello()
    {
        var entries = new (string Name, Func<ServerHandshake, HandshakeStep> Invoke)[]
        {
            ("SubmitAuthResult", h => h.SubmitAuthResult(HandshakeTestData.AuthSuccess(), 0, 100)),
            ("AcceptSelectCharacter", h => h.AcceptSelectCharacter(HandshakeTestData.Selection(), 0, 100)),
            ("AcknowledgeContent", h => h.AcknowledgeContent(0, 100)),
            ("AcceptZoneReady", h => h.AcceptZoneReady(HandshakeTestData.ZoneReady(), 0)),
        };

        foreach ((var name, var invoke) in entries)
        {
            var server = HandshakeTestData.NewServer();
            var step = invoke(server);

            Assert.True(step.IsRejected, name);
            Assert.Equal(ProtocolErrorCode.InvalidState, step.Error!.Value.Code);
            Assert.Equal(ServerHandshakeState.Closed, server.State);
        }
    }

    [Fact]
    public void AcceptClientHello_MajorMismatch_Rejects()
    {
        var server = HandshakeTestData.NewServer();

        var step = server.AcceptClientHello(HandshakeTestData.Hello(version: new ProtocolVersion(2, 0)), 0, 100);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.VersionMismatch, step.Error!.Value.Code);
        Assert.Equal(ServerHandshakeState.Closed, server.State);
        Assert.Equal(ProtocolErrorCode.VersionMismatch, server.Error!.Value.Code);
    }

    [Fact]
    public void AcceptClientHello_SchemaMismatch_RejectsWithBuildMismatch()
    {
        var server = HandshakeTestData.NewServer();

        var step = server.AcceptClientHello(
            HandshakeTestData.Hello(schemaHash: Core.Hashing.ContentHash.FromUtf8("other build")),
            0,
            100
        );

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.SchemaMismatch, step.Error!.Value.Code);
        Assert.Contains("Update required", step.Error!.Value.Detail, StringComparison.Ordinal);
        Assert.Equal(ServerHandshakeState.Closed, server.State);
    }

    [Fact]
    public void AcceptClientHello_MinorMismatch_IsAllowed()
    {
        var server = HandshakeTestData.NewServer();

        var step = server.AcceptClientHello(HandshakeTestData.Hello(version: new ProtocolVersion(1, 7)), 0, 100);

        Assert.Equal(HandshakeAction.SendServerHello, step.Action);
        Assert.Equal(ServerHandshakeState.AwaitingAuthResult, server.State);
    }

    [Fact]
    public void AcceptClientHello_MissingRequiredCapability_Rejects()
    {
        var server = HandshakeTestData.NewServer(requiredCapabilities: 8);

        var step = server.AcceptClientHello(HandshakeTestData.Hello(capabilities: 4), 0, 100);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.VersionMismatch, step.Error!.Value.Code);
        Assert.Equal(ServerHandshakeState.Closed, server.State);
    }

    [Fact]
    public void AcceptClientHello_ExtraCapabilities_AreAllowed()
    {
        var server = HandshakeTestData.NewServer(requiredCapabilities: 8);

        var step = server.AcceptClientHello(HandshakeTestData.Hello(capabilities: 1 | 8 | 16), 0, 100);

        Assert.Equal(HandshakeAction.SendServerHello, step.Action);
        Assert.Equal(25ul, server.ClientCapabilities);
    }

    [Fact]
    public void AcceptClientHello_DeadlinePassed_RejectsWithTimeout()
    {
        var server = HandshakeTestData.NewServer(deadline: 10);

        var step = server.AcceptClientHello(HandshakeTestData.Hello(), 10, 100);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.Timeout, step.Error!.Value.Code);
        Assert.Equal(ServerHandshakeState.Closed, server.State);
    }

    [Fact]
    public void ClientHello_Twice_IsInvalid()
    {
        var server = HandshakeTestData.NewServerAt(ServerHandshakeState.AwaitingAuthResult);

        var step = server.AcceptClientHello(HandshakeTestData.Hello(), 0, 100);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.InvalidState, step.Error!.Value.Code);
    }

    [Fact]
    public void SubmitAuthResult_ServerRefusal_SendsResultAndCloses()
    {
        var server = HandshakeTestData.NewServerAt(ServerHandshakeState.AwaitingAuthResult);

        var step = server.SubmitAuthResult(HandshakeTestData.AuthFailure(5), 0, 100);

        Assert.Equal(HandshakeAction.SendAuthResult, step.Action);
        Assert.False(step.IsRejected);
        Assert.Equal(ServerHandshakeState.Closed, server.State);
        Assert.True(server.IsClosed);
        Assert.NotNull(server.Error);
        Assert.Equal(ProtocolErrorCode.AuthFailed, server.Error!.Value.Code);
        Assert.Contains("5", server.Error!.Value.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void AcceptSelectCharacter_CharacterNotOffered_Rejects()
    {
        var server = HandshakeTestData.NewServerAt(ServerHandshakeState.AwaitingSelectCharacter);

        var step = server.AcceptSelectCharacter(
            HandshakeTestData.Selection(HandshakeTestData.OtherCharacterId),
            0,
            100
        );

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.CharacterNotFound, step.Error!.Value.Code);
        Assert.Equal(ServerHandshakeState.Closed, server.State);
    }

    [Fact]
    public void AcceptZoneReady_ContentRevisionDrift_Rejects()
    {
        var server = HandshakeTestData.NewServerAt(ServerHandshakeState.AwaitingZoneReady);
        var drifted = new ZoneReady(HandshakeTestData.ZoneId, Guid.Empty);

        var step = server.AcceptZoneReady(drifted, 0);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.ContentMismatch, step.Error!.Value.Code);
        Assert.Equal(ServerHandshakeState.Closed, server.State);
    }

    [Fact]
    public void AcceptZoneReady_EmptyZoneId_Rejects()
    {
        var server = HandshakeTestData.NewServerAt(ServerHandshakeState.AwaitingZoneReady);
        var ready = new ZoneReady(Guid.Empty, HandshakeTestData.ContentRevision);

        var step = server.AcceptZoneReady(ready, 0);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.BadFrame, step.Error!.Value.Code);
        Assert.Equal(ServerHandshakeState.Closed, server.State);
        Assert.False(server.CanSendSnapshot);
    }

    [Theory]
    [MemberData(nameof(PreActiveStates))]
    public void RequestSnapshot_BeforeZoneReady_ThrowsLocalFailureWithoutClosing(ServerHandshakeState state)
    {
        var server = HandshakeTestData.NewServerAt(state);
        Assert.False(server.CanSendSnapshot);

        Assert.Throws<InvalidOperationException>(() => server.RequestSnapshot());

        // Local misuse never fabricates a peer-facing rejection.
        Assert.Null(server.Error);
        Assert.Equal(state, server.State);
        Assert.False(server.CanSendSnapshot);
    }

    [Theory]
    [MemberData(nameof(PreActiveStates))]
    public void RequestCommand_BeforeActive_ThrowsLocalFailureWithoutClosing(ServerHandshakeState state)
    {
        var server = HandshakeTestData.NewServerAt(state);
        Assert.False(server.CanAcceptCommand);

        Assert.Throws<InvalidOperationException>(() => server.RequestCommand());

        Assert.Null(server.Error);
        Assert.Equal(state, server.State);
        Assert.False(server.CanAcceptCommand);
    }

    [Theory]
    [MemberData(nameof(PreActiveStates))]
    public void AcceptProtocolError_FromEveryPreActiveState_TerminatesAndPreservesTheReason(ServerHandshakeState state)
    {
        var server = HandshakeTestData.NewServerAt(state);
        var peer = new ProtocolError((ushort)ProtocolErrorCode.ContentMismatch, "peer says the content differs");

        var step = server.AcceptProtocolError(peer);

        Assert.True(step.IsTerminated);
        Assert.Equal(HandshakeAction.Terminated, step.Action);
        Assert.False(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.ContentMismatch, step.Error!.Value.Code);
        Assert.Equal("peer says the content differs", step.Error!.Value.Detail);
        Assert.Equal(ServerHandshakeState.Closed, server.State);
        Assert.True(server.IsClosed);
        Assert.Equal(step.Error, server.Error);
    }

    [Fact]
    public void AcceptProtocolError_IsIdempotentAndKeepsTheFirstReason()
    {
        var server = HandshakeTestData.NewServerAt(ServerHandshakeState.AwaitingZoneReady);
        var first = new ProtocolError((ushort)ProtocolErrorCode.Timeout, "first reason");
        var second = new ProtocolError((ushort)ProtocolErrorCode.Internal, "second reason");

        var firstStep = server.AcceptProtocolError(first);
        var secondStep = server.AcceptProtocolError(second);

        Assert.True(secondStep.IsTerminated);
        Assert.Equal(firstStep.Error, secondStep.Error);
        Assert.Equal(ProtocolErrorCode.Timeout, server.Error!.Value.Code);
        Assert.Equal("first reason", server.Error!.Value.Detail);
        Assert.Equal(ServerHandshakeState.Closed, server.State);

        // A later message never turns the terminal state into a reply.
        var afterTermination = server.AcceptClientHello(HandshakeTestData.Hello(), 0, 100);
        Assert.True(afterTermination.IsTerminated);
        Assert.False(afterTermination.IsRejected);
        Assert.Equal(firstStep.Error, afterTermination.Error);
    }

    [Fact]
    public void ActiveState_AllowsSnapshotsAndCommands()
    {
        var server = HandshakeTestData.NewServerAt(ServerHandshakeState.Active);

        Assert.True(server.CanSendSnapshot);
        Assert.True(server.CanAcceptCommand);
        Assert.Equal(HandshakeAction.None, server.RequestSnapshot().Action);
        Assert.Equal(HandshakeAction.None, server.RequestCommand().Action);
        Assert.Equal(ServerHandshakeState.Active, server.State);
    }

    [Fact]
    public void Close_IsIdempotentAndPreservesTheError()
    {
        var server = HandshakeTestData.NewServer();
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
        var server = HandshakeTestData.NewServer(deadline: 25);

        var step = server.CheckDeadline(26);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.Timeout, step.Error!.Value.Code);
    }

    [Fact]
    public void Constructor_RequiresSessionToken()
    {
        Assert.Throws<ArgumentException>(() =>
            new ServerHandshake(
                new ServerHandshakeOptions(
                    HandshakeTestData.Version,
                    HandshakeTestData.ContractHash,
                    Guid.Empty,
                    30,
                    10,
                    HandshakeTestData.ContentRevision,
                    HandshakeTestData.ManifestHash,
                    1,
                    0,
                    0
                )
            )
        );
    }

    [Fact]
    public void Constructor_RequiresNonZeroRates()
    {
        Assert.Throws<ArgumentException>(() =>
            new ServerHandshake(
                new ServerHandshakeOptions(
                    HandshakeTestData.Version,
                    HandshakeTestData.ContractHash,
                    HandshakeTestData.SessionToken,
                    0,
                    10,
                    HandshakeTestData.ContentRevision,
                    HandshakeTestData.ManifestHash,
                    1,
                    0,
                    0
                )
            )
        );
    }

    [Fact]
    public void Constructor_RequiresNonEmptySchemaHash()
    {
        Assert.Throws<ArgumentException>(() =>
            new ServerHandshake(
                new ServerHandshakeOptions(
                    HandshakeTestData.Version,
                    Core.Hashing.ContentHash.Empty,
                    HandshakeTestData.SessionToken,
                    30,
                    10,
                    HandshakeTestData.ContentRevision,
                    HandshakeTestData.ManifestHash,
                    1,
                    0,
                    0
                )
            )
        );
    }

    [Fact]
    public void Constructor_RequiresNonZeroMajorVersion()
    {
        Assert.Throws<ArgumentException>(() =>
            new ServerHandshake(
                new ServerHandshakeOptions(
                    new ProtocolVersion(0, 1),
                    HandshakeTestData.ContractHash,
                    HandshakeTestData.SessionToken,
                    30,
                    10,
                    HandshakeTestData.ContentRevision,
                    HandshakeTestData.ManifestHash,
                    1,
                    0,
                    0
                )
            )
        );
    }

    [Fact]
    public void Constructor_RequiresNonZeroSnapshotRate()
    {
        Assert.Throws<ArgumentException>(() =>
            new ServerHandshake(
                new ServerHandshakeOptions(
                    HandshakeTestData.Version,
                    HandshakeTestData.ContractHash,
                    HandshakeTestData.SessionToken,
                    30,
                    0,
                    HandshakeTestData.ContentRevision,
                    HandshakeTestData.ManifestHash,
                    1,
                    0,
                    0
                )
            )
        );
    }

    [Fact]
    public void SubmitAuthResult_ServerRefusal_ClosesAfterSend()
    {
        var server = HandshakeTestData.NewServerAt(ServerHandshakeState.AwaitingAuthResult);

        var step = server.SubmitAuthResult(HandshakeTestData.AuthFailure(5), 0, 100);

        // The caller writes the AuthResult, then closes: the verdict is the payload,
        // not a ProtocolError, so the step carries no Error and is not a rejection.
        Assert.Equal(HandshakeAction.SendAuthResult, step.Action);
        Assert.Null(step.Error);
        Assert.False(step.IsRejected);
        Assert.False(step.IsTerminated);
        Assert.True(step.CloseAfterSend);
        Assert.Equal(ServerHandshakeState.Closed, server.State);
        Assert.Equal(ProtocolErrorCode.AuthFailed, server.Error!.Value.Code);
    }

    [Fact]
    public void FailedLoginEcho_TerminatesWithoutASecondProtocolError()
    {
        var server = HandshakeTestData.NewServerAt(ServerHandshakeState.AwaitingAuthResult);
        var refusal = server.SubmitAuthResult(HandshakeTestData.AuthFailure(5), 0, 100);
        Assert.True(refusal.CloseAfterSend);
        var local = server.Error!.Value;

        // The client echoes the failed login back as a ProtocolError.
        var step = server.AcceptProtocolError(new ProtocolError((ushort)ProtocolErrorCode.AuthFailed, "login failed"));

        Assert.Equal(HandshakeAction.Terminated, step.Action);
        Assert.True(step.IsTerminated);
        Assert.False(step.IsRejected);
        Assert.False(step.CloseAfterSend);
        Assert.Equal(local, step.Error!.Value);
        Assert.Equal(step.Error, server.Error);
    }

    [Fact]
    public void AcceptProtocolError_InActive_IsSessionFatal()
    {
        var server = HandshakeTestData.NewServerAt(ServerHandshakeState.Active);

        var step = server.AcceptProtocolError(new ProtocolError((ushort)ProtocolErrorCode.Internal, "peer gave up"));

        Assert.Equal(HandshakeAction.Terminated, step.Action);
        Assert.Equal(ProtocolErrorCode.Internal, step.Error!.Value.Code);
        Assert.Equal(ServerHandshakeState.Closed, server.State);
        Assert.False(server.CanSendSnapshot);
        Assert.False(server.CanAcceptCommand);
    }

    [Fact]
    public void CheckDeadline_AfterPeerTermination_ReportsThePeerReasonNotATimeout()
    {
        var server = HandshakeTestData.NewServerAt(ServerHandshakeState.AwaitingZoneReady);
        server.AcceptProtocolError(
            new ProtocolError((ushort)ProtocolErrorCode.ContentMismatch, "peer cannot load the content")
        );

        var step = server.CheckDeadline(long.MaxValue);

        Assert.Equal(HandshakeAction.Terminated, step.Action);
        Assert.False(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.ContentMismatch, step.Error!.Value.Code);
        Assert.Equal("peer cannot load the content", step.Error!.Value.Detail);
    }

    [Fact]
    public void CleanClose_LeavesLaterCallsSilent()
    {
        var server = HandshakeTestData.NewServerAt(ServerHandshakeState.AwaitingZoneReady);
        Assert.Equal(HandshakeStep.Continue, server.Close());

        var deadline = server.CheckDeadline(0);
        var late = server.AcceptZoneReady(HandshakeTestData.ZoneReady(), 0);

        Assert.Equal(HandshakeStep.Continue, deadline);
        Assert.Equal(HandshakeAction.None, late.Action);
        Assert.Null(late.Error);
        Assert.Null(server.Error);
        Assert.True(server.IsClosed);
    }

    [Fact]
    public void RequestSnapshotAndCommand_AfterCleanClose_ThrowAndMutateNothing()
    {
        var server = HandshakeTestData.NewServerAt(ServerHandshakeState.Closed);

        Assert.Throws<InvalidOperationException>(() => server.RequestSnapshot());
        Assert.Throws<InvalidOperationException>(() => server.RequestCommand());

        Assert.Equal(ServerHandshakeState.Closed, server.State);
        Assert.Null(server.Error);
        Assert.False(server.CanSendSnapshot);
        Assert.False(server.CanAcceptCommand);
    }
}
