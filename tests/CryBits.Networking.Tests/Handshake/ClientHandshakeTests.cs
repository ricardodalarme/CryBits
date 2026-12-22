using CryBits.Networking.Handshake;
using CryBits.Networking.Messages;
using ProtocolRejection = CryBits.Networking.Errors.ProtocolRejection;
using ProtocolErrorCode = CryBits.Networking.Errors.ProtocolErrorCode;

namespace CryBits.Networking.Tests.Handshake;

/// <summary>Client-side handshake transitions, rejections, and deadlines.</summary>
public sealed class ClientHandshakeTests
{
    public static TheoryData<ClientHandshakeState> PreActiveStates => new()
    {
        ClientHandshakeState.Connecting,
        ClientHandshakeState.AwaitingServerHello,
        ClientHandshakeState.Authenticating,
        ClientHandshakeState.AwaitingAuthResult,
        ClientHandshakeState.SelectingCharacter,
        ClientHandshakeState.AwaitingContentManifest,
        ClientHandshakeState.LoadingContent,
        ClientHandshakeState.AwaitingZoneReady,
    };

    [Fact]
    public void EveryEntryPoint_RejectsWhileConnecting()
    {
        var entries = new (string Name, Func<ClientHandshake, HandshakeStep> Invoke)[]
        {
            ("AcceptServerHello", h => h.AcceptServerHello(HandshakeTestData.ServerHello(), 0, 100)),
            ("SubmitAuthenticate", h => h.SubmitAuthenticate(HandshakeTestData.Credentials(), 0, 100)),
            ("AcceptAuthResult", h => h.AcceptAuthResult(HandshakeTestData.AuthSuccess(), 0, 100)),
            ("SubmitSelectCharacter", h => h.SubmitSelectCharacter(HandshakeTestData.Selection(), 0, 100)),
            ("AcceptContentManifest", h => h.AcceptContentManifest(new ContentManifest(HandshakeTestData.ContentRevision, 1, HandshakeTestData.ManifestHash, HandshakeTestData.ZoneReady().ZoneId), 0, 100)),
            ("SubmitZoneReady", h => h.SubmitZoneReady(HandshakeTestData.ZoneReady(), 0, 100)),
            ("AcceptZoneData", h => h.AcceptZoneData(0)),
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
        ProtocolRejection first = client.Error!.Value;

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
        var wrong = new AuthResult(HandshakeTestData.AccountId, [.. new CharacterSummary[7]], 0);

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
    public void RequestCommand_BeforeActive_ThrowsLocalFailureWithoutClosing()
    {
        ClientHandshake client = HandshakeTestData.NewClientAt(ClientHandshakeState.AwaitingZoneReady);

        Assert.Throws<InvalidOperationException>(() => client.RequestCommand());

        // A local caller defect must not fabricate a peer-facing rejection.
        Assert.Null(client.Error);
        Assert.Equal(ClientHandshakeState.AwaitingZoneReady, client.State);
        Assert.False(client.CanSendCommand);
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

    [Theory]
    [MemberData(nameof(PreActiveStates))]
    public void AcceptProtocolError_FromEveryPreActiveState_TerminatesAndPreservesTheReason(
        ClientHandshakeState state)
    {
        ClientHandshake client = HandshakeTestData.NewClientAt(state);
        var peer = new CryBits.Networking.Messages.ProtocolError(
            (ushort)ProtocolErrorCode.SchemaMismatch,
            "peer says the builds differ");

        HandshakeStep step = client.AcceptProtocolError(peer);

        Assert.True(step.IsTerminated);
        Assert.Equal(HandshakeAction.Terminated, step.Action);
        Assert.False(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.SchemaMismatch, step.Error!.Value.Code);
        Assert.Equal("peer says the builds differ", step.Error!.Value.Detail);
        Assert.Equal(ClientHandshakeState.Closed, client.State);
        Assert.True(client.IsClosed);
        Assert.Equal(step.Error, client.Error);
    }

    [Fact]
    public void AcceptProtocolError_IsIdempotentAndKeepsTheFirstReason()
    {
        ClientHandshake client = HandshakeTestData.NewClientAt(ClientHandshakeState.AwaitingAuthResult);
        var first = new CryBits.Networking.Messages.ProtocolError(
            (ushort)ProtocolErrorCode.AuthFailed,
            "first reason");
        var second = new CryBits.Networking.Messages.ProtocolError(
            (ushort)ProtocolErrorCode.Timeout,
            "second reason");

        HandshakeStep firstStep = client.AcceptProtocolError(first);
        HandshakeStep secondStep = client.AcceptProtocolError(second);

        Assert.True(secondStep.IsTerminated);
        Assert.Equal(firstStep.Error, secondStep.Error);
        Assert.Equal(ProtocolErrorCode.AuthFailed, client.Error!.Value.Code);
        Assert.Equal("first reason", client.Error!.Value.Detail);
        Assert.Equal(ClientHandshakeState.Closed, client.State);

        // A later message never turns the terminal state into a reply.
        HandshakeStep afterTermination = client.AcceptServerHello(HandshakeTestData.ServerHello(), 0, 100);
        Assert.True(afterTermination.IsTerminated);
        Assert.False(afterTermination.IsRejected);
        Assert.Equal(firstStep.Error, afterTermination.Error);
    }

    [Fact]
    public void AcceptProtocolError_UnknownCode_KeepsTheRawWireValueForDiagnosis()
    {
        ClientHandshake client = HandshakeTestData.NewClientAt(ClientHandshakeState.AwaitingServerHello);
        var peer = new CryBits.Networking.Messages.ProtocolError(60000, "unmapped");

        HandshakeStep step = client.AcceptProtocolError(peer);

        Assert.Equal(ProtocolErrorCode.Internal, step.Error!.Value.Code);
        Assert.Contains("60000", step.Error!.Value.Detail, StringComparison.Ordinal);
        Assert.Contains("unmapped", step.Error!.Value.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void AcceptServerHello_EmptySessionToken_Rejects()
    {
        ClientHandshake client = HandshakeTestData.NewClientAt(ClientHandshakeState.AwaitingServerHello);
        var hello = new ServerHello(Guid.Empty, 30, 10, HandshakeTestData.ManifestHash, 9000, 0);

        HandshakeStep step = client.AcceptServerHello(hello, 0, 100);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.BadFrame, step.Error!.Value.Code);
        Assert.Equal(ClientHandshakeState.Closed, client.State);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(30, 0)]
    public void AcceptServerHello_ZeroRates_Rejects(ushort tickRate, ushort snapshotRate)
    {
        ClientHandshake client = HandshakeTestData.NewClientAt(ClientHandshakeState.AwaitingServerHello);
        var hello = new ServerHello(
            HandshakeTestData.SessionToken,
            tickRate,
            snapshotRate,
            HandshakeTestData.ManifestHash,
            9000,
            0);

        HandshakeStep step = client.AcceptServerHello(hello, 0, 100);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.BadFrame, step.Error!.Value.Code);
        Assert.Equal(ClientHandshakeState.Closed, client.State);
    }

    [Fact]
    public void Constructor_RequiresClientVersion()
    {
        Assert.Throws<ArgumentException>(() => new ClientHandshake(new ClientHandshakeOptions(
            HandshakeTestData.Version,
            HandshakeTestData.ContractHash,
            string.Empty,
            HandshakeTestData.ContentRevision,
            0)));
    }

    [Fact]
    public void Constructor_RequiresNonEmptySchemaHash()
    {
        Assert.Throws<ArgumentException>(() => new ClientHandshake(new ClientHandshakeOptions(
            HandshakeTestData.Version,
            CryBits.Core.Hashing.ContentHash.Empty,
            HandshakeTestData.ClientVersion,
            HandshakeTestData.ContentRevision,
            0)));
    }

    [Fact]
    public void Constructor_RequiresNonZeroMajorVersion()
    {
        Assert.Throws<ArgumentException>(() => new ClientHandshake(new ClientHandshakeOptions(
            new ProtocolVersion(0, 9),
            HandshakeTestData.ContractHash,
            HandshakeTestData.ClientVersion,
            HandshakeTestData.ContentRevision,
            0)));
    }

    [Fact]
    public void AcceptProtocolError_AfterLocalDeadlineFailure_TerminatesWithTheLocalReason()
    {
        ClientHandshake client = HandshakeTestData.NewClient(deadline: 10);
        client.Begin();
        HandshakeStep timeout = client.CheckDeadline(10);
        Assert.True(timeout.IsRejected);
        ProtocolRejection local = client.Error!.Value;

        HandshakeStep step = client.AcceptProtocolError(new CryBits.Networking.Messages.ProtocolError(
            (ushort)ProtocolErrorCode.Timeout,
            "peer echoes the timeout"));

        Assert.Equal(HandshakeAction.Terminated, step.Action);
        Assert.True(step.IsTerminated);
        Assert.False(step.IsRejected);
        Assert.Equal(local, step.Error!.Value);
        Assert.DoesNotContain("peer echoes the timeout", step.Error!.Value.Detail, StringComparison.Ordinal);
        Assert.Equal(step.Error, client.Error);
    }

    [Fact]
    public void AcceptProtocolError_AfterCleanClose_TerminatesWithoutSynthesizedInvalidState()
    {
        ClientHandshake client = HandshakeTestData.NewClientAt(ClientHandshakeState.Active);
        Assert.Equal(HandshakeStep.Continue, client.Close());
        Assert.Null(client.Error);

        HandshakeStep step = client.AcceptProtocolError(new CryBits.Networking.Messages.ProtocolError(
            (ushort)ProtocolErrorCode.ContentMismatch,
            "peer closed with content mismatch"));

        Assert.Equal(HandshakeAction.Terminated, step.Action);
        Assert.True(step.IsTerminated);
        Assert.False(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.ContentMismatch, step.Error!.Value.Code);
        Assert.NotEqual(ProtocolErrorCode.InvalidState, step.Error!.Value.Code);
        Assert.Equal(step.Error, client.Error);
    }

    [Fact]
    public void AcceptProtocolError_InActive_IsSessionFatal()
    {
        ClientHandshake client = HandshakeTestData.NewClientAt(ClientHandshakeState.Active);

        HandshakeStep step = client.AcceptProtocolError(new CryBits.Networking.Messages.ProtocolError(
            (ushort)ProtocolErrorCode.RateLimited,
            "peer gave up"));

        Assert.Equal(HandshakeAction.Terminated, step.Action);
        Assert.Equal(ProtocolErrorCode.RateLimited, step.Error!.Value.Code);
        Assert.Equal(ClientHandshakeState.Closed, client.State);
        Assert.False(client.CanSendCommand);
        Assert.False(client.CanReceiveSnapshot);
        Assert.Throws<InvalidOperationException>(() => client.RequestCommand());
    }

    [Fact]
    public void CheckDeadline_AfterPeerTermination_ReportsThePeerReasonNotATimeout()
    {
        ClientHandshake client = HandshakeTestData.NewClientAt(ClientHandshakeState.AwaitingAuthResult);
        client.AcceptProtocolError(new CryBits.Networking.Messages.ProtocolError(
            (ushort)ProtocolErrorCode.AuthFailed,
            "peer refused the credentials"));

        HandshakeStep step = client.CheckDeadline(long.MaxValue);

        Assert.Equal(HandshakeAction.Terminated, step.Action);
        Assert.False(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.AuthFailed, step.Error!.Value.Code);
        Assert.Equal("peer refused the credentials", step.Error!.Value.Detail);
    }

    [Fact]
    public void CleanClose_LeavesLaterCallsSilent()
    {
        ClientHandshake client = HandshakeTestData.NewClientAt(ClientHandshakeState.AwaitingServerHello);
        Assert.Equal(HandshakeStep.Continue, client.Close());

        HandshakeStep deadline = client.CheckDeadline(0);
        HandshakeStep late = client.AcceptServerHello(HandshakeTestData.ServerHello(), 0, 100);

        Assert.Equal(HandshakeStep.Continue, deadline);
        Assert.Equal(HandshakeAction.None, late.Action);
        Assert.Null(late.Error);
        Assert.Null(client.Error);
        Assert.True(client.IsClosed);
    }

    [Fact]
    public void RequestCommand_AfterCleanClose_ThrowsAndMutatesNothing()
    {
        ClientHandshake client = HandshakeTestData.NewClientAt(ClientHandshakeState.Active);
        client.Close();

        Assert.Throws<InvalidOperationException>(() => client.RequestCommand());

        Assert.Equal(ClientHandshakeState.Closed, client.State);
        Assert.Null(client.Error);
        Assert.True(client.IsClosed);
    }

    [Fact]
    public void SubmitZoneReady_EmptyZoneId_Rejects()
    {
        ClientHandshake client = HandshakeTestData.NewClientAt(ClientHandshakeState.LoadingContent);
        var ready = new ZoneReady(Guid.Empty, HandshakeTestData.ContentRevision);

        HandshakeStep step = client.SubmitZoneReady(ready, 0, 100);

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.BadFrame, step.Error!.Value.Code);
        Assert.Contains("zone", step.Error!.Value.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(ClientHandshakeState.Closed, client.State);
        Assert.Equal(Guid.Empty, client.ZoneId);
    }
}
