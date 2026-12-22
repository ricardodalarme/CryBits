using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Net.Abstractions;
using CryBits.Persistence.Models;
using CryBits.Protocol.Errors;
using CryBits.Protocol.Handshake;
using CryBits.Protocol.Messages;
using CryBits.Server.Characters;
using CryBits.Server.Options;
using CryBits.Server.Sessions;
using CryBits.Server.Ticking;
using CryBits.Server.Tests;
using CryBits.Simulation.Contracts.Commands;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Ecs.Spatial;
using VitalsComponent = CryBits.Simulation.Contracts.Components.Vitals;
using WireProtocolError = CryBits.Protocol.Messages.ProtocolError;

namespace CryBits.Server.Tests.Integration;

/// <summary>
/// Covers the online server handshake over the in-memory channel, every refusal path, the character spawn
/// producer on zone entry, and the commands and drain save that follow activation.
/// </summary>
public sealed class OnlineHandshakeTests
{
    private static readonly Guid OtherCharacterId = Guid.Parse("b1000000-0000-4000-8000-000000000002");

    [Fact]
    public async Task Full_online_handshake_reaches_active_and_spawns_the_character()
    {
        PartyRecord party = TestData.Party(TestData.CharacterId, OtherCharacterId);
        await using var harness = new OnlineServerHarness(party: party);

        SessionActor actor = await harness.CompleteHandshakeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(SessionState.Active, actor.State);
        Assert.NotEqual(EntityHandle.None, actor.SpawnHandle);
        Assert.True(harness.Zone.World.Entities.IsAlive(actor.SpawnHandle));
        Assert.Equal(EntityKeyFor(harness.Character.Id), harness.Zone.World.Entities.Key(actor.SpawnHandle));

        EntityHandle handle = actor.SpawnHandle;
        Assert.Equal(new TilePosition(4, 5), harness.Zone.World.Read<Position>(handle).Tile);
        Assert.Equal(TestData.Map, harness.Zone.World.Read<Position>(handle).Map);
        Assert.Equal("Alice", harness.Zone.World.Read<PlayerProfile>(handle).Name.ToString());
        Assert.Equal(TestData.ClassId, harness.Zone.World.Read<PlayerProfile>(handle).Class);
        Assert.Equal(80, harness.Zone.World.Read<VitalsComponent>(handle).Hp);
        Assert.Equal(100, harness.Zone.World.Read<VitalsComponent>(handle).MaxHp);
        Assert.Equal(7, harness.Zone.World.Read<Progression>(handle).Level);
        Assert.Equal(1234, harness.Zone.World.Read<Progression>(handle).Experience);
        Assert.Equal(1, harness.Zone.World.Read<InventoryState>(handle).UsedSlotCount);
        Assert.Equal(1, harness.Zone.World.Read<EquipmentState>(handle).UsedSlotCount);
        Assert.Equal(1, harness.Zone.World.Read<HotbarState>(handle).UsedSlotCount);
        Assert.Equal(
            new AssetId(Guid.Parse("88888888-8888-8888-8888-888888888888")),
            harness.Zone.World.Read<Appearance>(handle).Sprite);
        Assert.Equal(1, harness.Zone.Spatial.Count);
        Assert.Contains(
            handle,
            harness.Zone.Spatial.QueryChunk(ChunkCoord.FromTile(new TilePosition(4, 5))).ToArray());

        Assert.True(
            harness.Parties.TryGetParty(EntityKeyFor(harness.Character.Id), out PartyView view));
        Assert.True(view.Exists);
        Assert.Equal(2, view.MemberCount);
        Assert.True(view.Contains(EntityKeyFor(OtherCharacterId)));

        Assert.Equal(0, harness.Queue.Count);
        Assert.Equal(0, harness.Host.ObserverCount);
    }

    [Fact]
    public async Task Bad_credentials_are_refused_with_a_framed_auth_result_and_single_close()
    {
        await using var harness = new OnlineServerHarness();
        SessionActor actor = await harness.ConnectAsync(TestContext.Current.CancellationToken);

        await harness.SendHandshakeAsync(
            MessageIds.ClientHello,
            new ClientHello(
                new ProtocolVersion(1, 0),
                ProtocolSchema.Hash,
                "crybits-test-client",
                harness.Content.Revision.Value,
                (ulong)ProtocolCapabilities.Snapshots),
            TestContext.Current.CancellationToken);
        var hello = await harness.ReadControlAsync(TestContext.Current.CancellationToken);
        Assert.Equal(MessageIds.ServerHello, hello.MessageId);

        await harness.SendHandshakeAsync(
            MessageIds.Authenticate,
            new Authenticate(harness.Username, "wrong-password", Guid.Parse("a0000000-0000-4000-8000-000000000001")),
            TestContext.Current.CancellationToken);
        var refusal = await harness.ReadControlAsync(TestContext.Current.CancellationToken);

        Assert.Equal(MessageIds.AuthResult, refusal.MessageId);
        var result = Assert.IsType<AuthResult>(refusal.Payload);
        Assert.Equal((ushort)ProtocolErrorCode.AuthFailed, result.ErrorCode);
        Assert.Equal(8, result.Characters.Length);
        Assert.All(result.Characters, slot => Assert.Equal(Guid.Empty, slot.CharacterId));

        await Wait.UntilAsync(
            () => actor.State == SessionState.Closed && harness.Channel!.CloseCount == 1,
            "the credentials refusal to close the session once");
        Assert.Equal(SessionCloseReason.AuthenticationRejected, actor.CloseReason);
        Assert.DoesNotContain((ushort)MessageIds.ProtocolError, harness.SentControlMessageIds());
        Assert.Equal(EntityHandle.None, actor.SpawnHandle);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Version_or_schema_mismatch_is_refused_with_a_framed_protocol_error(bool versionMismatch)
    {
        await using var harness = new OnlineServerHarness();
        SessionActor actor = await harness.ConnectAsync(TestContext.Current.CancellationToken);

        await harness.SendHandshakeAsync(
            MessageIds.ClientHello,
            new ClientHello(
                versionMismatch ? new ProtocolVersion(2, 0) : new ProtocolVersion(1, 0),
                versionMismatch ? ProtocolSchema.Hash : ContentHash.FromUtf8("different-schema"),
                "crybits-test-client",
                harness.Content.Revision.Value,
                (ulong)ProtocolCapabilities.Snapshots),
            TestContext.Current.CancellationToken);

        var refusal = await harness.ReadControlAsync(TestContext.Current.CancellationToken);
        Assert.Equal(MessageIds.ProtocolError, refusal.MessageId);
        var error = Assert.IsType<WireProtocolError>(refusal.Payload);
        Assert.Equal(
            (ushort)(versionMismatch ? ProtocolErrorCode.VersionMismatch : ProtocolErrorCode.SchemaMismatch),
            error.Code);

        await Wait.UntilAsync(
            () => actor.State == SessionState.Closed && harness.Channel!.CloseCount == 1,
            "the version rejection to close the session once");
        Assert.Equal(SessionCloseReason.ProtocolViolation, actor.CloseReason);
        Assert.Single(harness.SentControlMessageIds(), id => id == MessageIds.ProtocolError);
    }

    [Fact]
    public async Task Duplicate_client_hello_is_refused_once()
    {
        await using var harness = new OnlineServerHarness();
        SessionActor actor = await harness.ConnectAsync(TestContext.Current.CancellationToken);
        var hello = new ClientHello(
            new ProtocolVersion(1, 0),
            ProtocolSchema.Hash,
            "crybits-test-client",
            harness.Content.Revision.Value,
            (ulong)ProtocolCapabilities.Snapshots);

        await harness.SendHandshakeAsync(MessageIds.ClientHello, hello, TestContext.Current.CancellationToken);
        var first = await harness.ReadControlAsync(TestContext.Current.CancellationToken);
        Assert.Equal(MessageIds.ServerHello, first.MessageId);

        await harness.SendHandshakeAsync(MessageIds.ClientHello, hello, TestContext.Current.CancellationToken);
        var second = await harness.ReadControlAsync(TestContext.Current.CancellationToken);

        Assert.Equal(MessageIds.ProtocolError, second.MessageId);
        Assert.Equal(
            (ushort)ProtocolErrorCode.InvalidState,
            Assert.IsType<WireProtocolError>(second.Payload).Code);
        await Wait.UntilAsync(
            () => actor.State == SessionState.Closed && harness.Channel!.CloseCount == 1,
            "the duplicate hello to close the session once");
        Assert.Equal(SessionCloseReason.ProtocolViolation, actor.CloseReason);
        Assert.Single(harness.SentControlMessageIds(), id => id == MessageIds.ProtocolError);
    }

    [Fact]
    public async Task Handshake_deadline_expiry_sends_a_framed_timeout_and_closes_once()
    {
        var options = new SessionTimeoutOptions
        {
            ConnectingMilliseconds = 1_000,
            AuthenticatingMilliseconds = 1_000,
            SelectingCharacterMilliseconds = 1_000,
            LoadingContentMilliseconds = 1_000,
            EnteringZoneMilliseconds = 1_000,
            ActiveIdleMilliseconds = 60_000,
            DrainingMilliseconds = 5_000,
        };
        await using var harness = new OnlineServerHarness(timeouts: options);
        SessionActor actor = await harness.ConnectAsync(TestContext.Current.CancellationToken);

        await harness.SendHandshakeAsync(
            MessageIds.ClientHello,
            new ClientHello(
                new ProtocolVersion(1, 0),
                ProtocolSchema.Hash,
                "crybits-test-client",
                harness.Content.Revision.Value,
                (ulong)ProtocolCapabilities.Snapshots),
            TestContext.Current.CancellationToken);
        var hello = await harness.ReadControlAsync(TestContext.Current.CancellationToken);
        Assert.Equal(MessageIds.ServerHello, hello.MessageId);

        harness.Clock.Advance(5_000);

        var refusal = await harness.ReadControlAsync(TestContext.Current.CancellationToken);
        Assert.Equal(MessageIds.ProtocolError, refusal.MessageId);
        Assert.Equal(
            (ushort)ProtocolErrorCode.Timeout,
            Assert.IsType<WireProtocolError>(refusal.Payload).Code);
        await Wait.UntilAsync(
            () => actor.State == SessionState.Closed && harness.Channel!.CloseCount == 1,
            "the expired handshake to close once");
        Assert.Equal(SessionCloseReason.Timeout, actor.CloseReason);
        Assert.Single(harness.SentControlMessageIds(), id => id == MessageIds.ProtocolError);
    }

    [Fact]
    public async Task Character_select_with_missing_state_is_refused()
    {
        await using var harness = new OnlineServerHarness(
            characters: new StubCharacterService(TestData.Character()));
        SessionActor actor = await harness.ConnectAsync(TestContext.Current.CancellationToken);

        await harness.SendHandshakeAsync(
            MessageIds.ClientHello,
            new ClientHello(
                new ProtocolVersion(1, 0),
                ProtocolSchema.Hash,
                "crybits-test-client",
                harness.Content.Revision.Value,
                (ulong)ProtocolCapabilities.Snapshots),
            TestContext.Current.CancellationToken);
        Assert.Equal(MessageIds.ServerHello, (await harness.ReadControlAsync(TestContext.Current.CancellationToken)).MessageId);

        await harness.SendHandshakeAsync(
            MessageIds.Authenticate,
            new Authenticate(harness.Username, harness.Password, Guid.Parse("a0000000-0000-4000-8000-000000000001")),
            TestContext.Current.CancellationToken);
        Assert.Equal(MessageIds.AuthResult, (await harness.ReadControlAsync(TestContext.Current.CancellationToken)).MessageId);

        await harness.SendHandshakeAsync(
            MessageIds.SelectCharacter,
            new SelectCharacter(harness.Character.Id),
            TestContext.Current.CancellationToken);
        var refusal = await harness.ReadControlAsync(TestContext.Current.CancellationToken);

        Assert.Equal(MessageIds.ProtocolError, refusal.MessageId);
        Assert.Equal(
            (ushort)ProtocolErrorCode.Internal,
            Assert.IsType<WireProtocolError>(refusal.Payload).Code);
        await Wait.UntilAsync(
            () => actor.State == SessionState.Closed && harness.Channel!.CloseCount == 1,
            "the missing character state refusal to close once");
        Assert.Equal(EntityHandle.None, actor.SpawnHandle);
        Assert.DoesNotContain((ushort)MessageIds.ContentManifest, harness.SentControlMessageIds());
    }

    [Fact]
    public async Task Zone_ready_before_content_is_refused_without_entering_the_zone()
    {
        await using var harness = new OnlineServerHarness(publishContent: false);
        SessionActor actor = await harness.ConnectAsync(TestContext.Current.CancellationToken);

        await harness.SendHandshakeAsync(
            MessageIds.ClientHello,
            new ClientHello(
                new ProtocolVersion(1, 0),
                ProtocolSchema.Hash,
                "crybits-test-client",
                Guid.Empty,
                (ulong)ProtocolCapabilities.Snapshots),
            TestContext.Current.CancellationToken);
        Assert.Equal(MessageIds.ServerHello, (await harness.ReadControlAsync(TestContext.Current.CancellationToken)).MessageId);

        await harness.SendHandshakeAsync(
            MessageIds.Authenticate,
            new Authenticate(harness.Username, harness.Password, Guid.Parse("a0000000-0000-4000-8000-000000000001")),
            TestContext.Current.CancellationToken);
        Assert.Equal(MessageIds.AuthResult, (await harness.ReadControlAsync(TestContext.Current.CancellationToken)).MessageId);

        await harness.SendHandshakeAsync(
            MessageIds.SelectCharacter,
            new SelectCharacter(harness.Character.Id),
            TestContext.Current.CancellationToken);
        var manifest = await harness.ReadControlAsync(TestContext.Current.CancellationToken);
        Assert.Equal(MessageIds.ContentManifest, manifest.MessageId);

        await harness.SendHandshakeAsync(
            MessageIds.ZoneReady,
            new ZoneReady(TestData.Zone.Value, Guid.Empty),
            TestContext.Current.CancellationToken);

        await Wait.UntilAsync(
            () => actor.State == SessionState.Closed && harness.Channel!.CloseCount == 1,
            "the not-ready zone refusal to close once");

        Assert.NotEqual(SessionState.Active, actor.State);
        Assert.Equal(SessionCloseReason.NotReady, actor.CloseReason);
        Assert.Equal(EntityHandle.None, actor.SpawnHandle);
        Assert.Equal(0, harness.Zone.World.Entities.AliveCount);
        Assert.DoesNotContain((ushort)MessageIds.ProtocolError, harness.SentControlMessageIds());
    }

    [Fact]
    public async Task Spawned_character_accepts_movement_and_attack_and_persists_on_drain()
    {
        await using var harness = new OnlineServerHarness();
        SessionActor actor = await harness.CompleteHandshakeAsync(TestContext.Current.CancellationToken);
        EntityHandle handle = actor.SpawnHandle;

        harness.Tick();
        Assert.Equal(1, harness.Host.ObserverCount);
        Assert.True(harness.Interest.TryGetObserver(actor.Id, out var observer));
        WireEntityId alias = observer.LocalPlayer;
        Assert.False(alias.IsNone);

        await harness.SendCommandAsync(
            MessageIds.Move,
            new Move(alias.Value, 1, WireDirection.Right, WireMovementMode.Walk),
            sequence: 1,
            TestContext.Current.CancellationToken);
        await Wait.UntilAsync(() => harness.Queue.Count > 0, "the move command to be queued by the actor");
        TickResult move = harness.Tick();

        Assert.Equal(1, move.CommandsAccepted);
        Assert.Equal(0, move.CommandsRejected);
        Assert.Contains(handle, harness.MoveProbe.Moved);
        Assert.Equal(new TilePosition(5, 5), harness.Zone.World.Read<Position>(handle).Tile);

        await harness.SendCommandAsync(
            MessageIds.Attack,
            new Attack(alias.Value, 2, alias.Value),
            sequence: 2,
            TestContext.Current.CancellationToken);
        await Wait.UntilAsync(() => harness.Queue.Count > 0, "the attack command to be queued by the actor");
        TickResult attack = harness.Tick();

        Assert.Equal(1, attack.CommandsAccepted);
        Assert.Equal(0, attack.CommandsRejected);
        Assert.Contains(handle, harness.AttackProbe.Attacked);

        await actor.DrainAsync(SessionCloseReason.ClientRequest, TestContext.Current.CancellationToken);
        Assert.True(
            await harness.Persistence.FlushAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));

        CharacterRecord saved = harness.Worker.Written.Last(record => record.Id == harness.Character.Id);
        Assert.True(saved.Version > 0);
        Assert.Equal(new TilePosition(5, 5), saved.State.Tile);
        Assert.Equal(TestData.Zone, saved.State.Zone);
    }

    [Fact]
    public async Task Transport_callback_only_enqueues_and_handshake_frames_never_reach_the_command_queue()
    {
        await using var harness = new OnlineServerHarness(startSessionManager: false);
        var transport = new RecordingTransport();
        SessionActor actor = harness.CreateDetachedActor(transport);
        var router = new SessionReceiveRouter(Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

        actor.TryEnqueue(new SessionMessage.TransportAccepted());
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);
        Assert.Equal(SessionState.Authenticating, actor.State);

        byte[] hello = harness.Frame(
            MessageIds.ClientHello,
            new ClientHello(
                new ProtocolVersion(1, 0),
                ProtocolSchema.Hash,
                "crybits-test-client",
                harness.Content.Revision.Value,
                (ulong)ProtocolCapabilities.Snapshots),
            MessageChannel.Control,
            sequence: 0);

        router.OnReceived(actor, TransportReceiveResult.Ok(ChannelKind.Control, hello));

        Assert.Equal(1, actor.InboxCount);
        Assert.Equal(SessionState.Authenticating, actor.State);
        Assert.Empty(transport.Sent);
        Assert.Equal(0, harness.Zone.World.Entities.AliveCount);
        Assert.Equal(0, harness.Queue.Count);

        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        Assert.Single(transport.Sent);
        Assert.Equal(0, harness.Zone.World.Entities.AliveCount);
        Assert.Equal(0, harness.Queue.Count);

        byte[] command = harness.Frame(
            MessageIds.Move,
            new Move(0, 1, WireDirection.Right, WireMovementMode.Walk),
            MessageChannel.Commands,
            sequence: 1);
        router.OnReceived(actor, TransportReceiveResult.Ok(ChannelKind.Commands, command));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal(SessionState.Closed, actor.State);
        Assert.Equal(SessionCloseReason.ProtocolViolation, actor.CloseReason);
        Assert.Equal(0, harness.Queue.Count);
        Assert.Equal(0, harness.Zone.World.Entities.AliveCount);
        Assert.Contains(
            transport.Sent,
            entry =>
            {
                var frame = CryBits.Protocol.Framing.FrameCodec.Read(
                    new System.Buffers.ReadOnlySequence<byte>(entry.Payload));
                return frame.Success && frame.Header.MessageId == MessageIds.ProtocolError;
            });
    }

    private static EntityKey EntityKeyFor(Guid characterId) => new(characterId);
}
