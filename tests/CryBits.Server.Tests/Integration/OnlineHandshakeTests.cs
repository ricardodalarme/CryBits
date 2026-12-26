using CryBits.Gameplay.Shared.Registration;
using CryBits.Contracts.Modules;
using CryBits.Testing;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Contracts.Movement;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Server.Party;
using CryBits.Networking.Versioning;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Results;
using CryBits.Core.Time;
using CryBits.Networking.Abstractions;
using CryBits.Persistence.Models;
using CryBits.Networking.Errors;
using CryBits.Networking.Messages;
using CryBits.Server.Characters;
using CryBits.Server.Options;
using CryBits.Server.Sessions;
using CryBits.Server.Ticking;
using CryBits.Server.Tests.Replication;
using CryBits.Simulation.Zones;
using CryBits.Gameplay.Shared.Vitals;

namespace CryBits.Server.Tests.Integration;

/// <summary>
/// Covers the online server handshake over the in-memory channel, every refusal path, the character spawn
/// producer on zone entry, and the commands and drain save that follow activation.
/// </summary>
public sealed class OnlineHandshakeTests
{
    private static readonly Guid OtherCharacterId = Guid.Parse("b1000000-0000-4000-8000-000000000002");
    private static readonly ZoneId SecondZone = new(Guid.Parse("12121212-1212-1212-1212-121212121212"));
    private static readonly MapId SecondMapId = new(Guid.Parse("a2000000-0000-4000-8000-000000000001"));
    private static readonly TilePosition WarpTile = new(6, 6);
    private static readonly TilePosition SecondSpawnTile = new(2, 2);

    [Fact]
    public async Task Full_online_handshake_reaches_active_and_spawns_the_character()
    {
        await using var harness = new OnlineServerHarness();
        harness.SeedParty(harness.Character.Id, OtherCharacterId);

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
        Assert.Equal(80, harness.Zone.World.Read<VitalPools>(handle).Hp);
        Assert.Equal(100, harness.Zone.World.Read<VitalPools>(handle).MaxHp);
        Assert.Equal(7, harness.Zone.World.Read<ProgressionState>(handle).Level);
        Assert.Equal(1234, harness.Zone.World.Read<ProgressionState>(handle).Experience);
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
    public async Task Character_creation_round_trips_the_chosen_look_to_the_spawn()
    {
        await using var harness = new OnlineServerHarness();
        OnlineServerHarness.OnlineClient client = await harness.ConnectClientAsync(TestContext.Current.CancellationToken);
        SessionActor actor = client.Actor;
        CancellationToken ct = TestContext.Current.CancellationToken;

        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.ClientHello,
            new ClientHello(
                new ProtocolVersion(1, 0),
                NetworkContract.HashFor(RpgShared.Model),
                "crybits-test-client",
                harness.Content.Revision.Value,
                (ulong)ProtocolCapabilities.Snapshots),
            ct);
        _ = await harness.ReadControlAsync(client.Channel, ct);
        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.Authenticate,
            new Authenticate(harness.Username, harness.Password, Guid.Parse("a0000000-0000-4000-8000-000000000001")),
            ct);
        _ = await harness.ReadControlAsync(client.Channel, ct);

        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.CreateCharacter,
            new CreateCharacter(
                "Bad Look",
                TestData.ClassId.Value,
                Guid.Parse("c1000000-0000-4000-8000-000000000099")),
            ct);
        var refused = await harness.ReadControlAsync(client.Channel, ct);
        var refusedList = Assert.IsType<CharacterList>(refused.Payload);
        Assert.Equal((ushort)AccountError.UnknownLook, refusedList.ErrorCode);

        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.CreateCharacter,
            new CreateCharacter("Bob", TestData.ClassId.Value, OnlineServerHarness.SecondLookId),
            ct);
        var createdMessage = await harness.ReadControlAsync(client.Channel, ct);
        var createdList = Assert.IsType<CharacterList>(createdMessage.Payload);
        Assert.Equal((ushort)AccountError.None, createdList.ErrorCode);
        CharacterSummary created = Assert.Single(createdList.Characters, summary => summary.Name == "Bob");
        CharacterRecord stored = harness.CharactersRepository.Characters[created.CharacterId];
        Assert.Equal(OnlineServerHarness.SecondLookId, stored.State.LookId);

        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.SelectCharacter,
            new SelectCharacter(created.CharacterId),
            ct);
        var manifest = await harness.ReadControlAsync(client.Channel, ct);
        var contentManifest = Assert.IsType<ContentManifest>(manifest.Payload);
        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.ZoneReady,
            new ZoneReady(TestData.Zone.Value, contentManifest.ContentRevision),
            ct);
        await Wait.UntilAsync(
            () => actor.State is SessionState.EnteringZone or SessionState.Active or SessionState.Closed
                || (actor.State == SessionState.EnteringZone && harness.SpawnRequests.Count > 0),
            "the created character to request a spawn");
        harness.Tick();
        await Wait.UntilAsync(() => actor.State == SessionState.Active, "the created character to spawn");

        Appearance appearance = harness.Zone.World.Read<Appearance>(actor.SpawnHandle);
        Assert.Equal(
            new ContentId<LookDefinition>(OnlineServerHarness.SecondLookId),
            appearance.Look);
    }

    [Fact]
    public async Task A_zone_transfer_to_a_map_of_another_zone_leaves_the_character_in_place()
    {
        await using var harness = new OnlineServerHarness();
        SessionActor actor = await harness.CompleteHandshakeAsync(TestContext.Current.CancellationToken);
        EntityHandle handle = actor.SpawnHandle;
        var targetZone = new ZoneId(Guid.CreateVersion7());
        _ = harness.World.AdoptZone(ReplicationTestKit.NewZone(harness.Content, zoneId: targetZone));
        harness.Snapshots.MarkBaseline(targetZone);

        // The destination map belongs to TestData.Zone, not to the named target zone.
        using (var write = harness.Zone.World.Write<ZoneTransfer>(handle))
        {
            write.Value = new ZoneTransfer(targetZone, TestData.Map, new TilePosition(4, 5), TransferState.Requested);
        }

        _ = harness.Tick();

        Assert.True(harness.Zone.World.Entities.IsAlive(handle));
        Assert.Equal(TestData.Zone, actor.Observer.Zone);
        Assert.Equal(0, harness.World.FindZone(targetZone)!.World.Entities.AliveCount);
    }

    [Fact]
    public async Task A_zone_transfer_without_a_matching_warp_leaves_the_character_in_place()
    {
        await using var harness = new OnlineServerHarness(
            contentSnapshot: BuildWarpContent(),
            withSecondZone: true);
        SessionActor actor = await harness.CompleteHandshakeAsync(TestContext.Current.CancellationToken);
        EntityHandle handle = actor.SpawnHandle;

        // The warp starts at WarpTile, but the character is still on its spawn tile.
        using (var write = harness.Zone.World.Write<ZoneTransfer>(handle))
        {
            write.Value = new ZoneTransfer(
                SecondZone,
                SecondMapId,
                SecondSpawnTile,
                TransferState.Requested);
        }

        _ = harness.Tick();

        Assert.True(harness.Zone.World.Entities.IsAlive(handle));
        Assert.Equal(TestData.Zone, actor.Observer.Zone);
        Assert.Equal(0, harness.SecondZone!.World.Entities.AliveCount);
        Assert.False(harness.Zone.World.Read<ZoneTransfer>(handle).HasTarget);
    }

    [Fact]
    public async Task A_failed_zone_transfer_rolls_back_the_target_copy()
    {
        await using var harness = new OnlineServerHarness(
            spawnerFactory: parties => new MissingCombatSpawner(new CharacterSpawner(parties)),
            contentSnapshot: BuildWarpContent(),
            withSecondZone: true);
        SessionActor actor = await harness.CompleteHandshakeAsync(TestContext.Current.CancellationToken);
        EntityHandle handle = actor.SpawnHandle;

        using (var write = harness.Zone.World.Write<Position>(handle))
        {
            write.Value = new Position(TestData.Map, WarpTile.ToWorldCenter(), Direction.Right);
        }

        using (var write = harness.Zone.World.Write<ZoneTransfer>(handle))
        {
            write.Value = new ZoneTransfer(
                SecondZone,
                SecondMapId,
                SecondSpawnTile,
                TransferState.Requested);
        }

        ulong secondRevisionBefore = harness.SecondZone!.World.Revision;
        _ = harness.Tick();

        // The copy succeeded, then preparing the copied player failed because it has no AttackState component:
        // the target copy is removed again and the source character stays in its zone.
        Assert.True(harness.Zone.World.Entities.IsAlive(handle));
        Assert.Equal(TestData.Zone, actor.Observer.Zone);
        Assert.Equal(0, harness.SecondZone!.World.Entities.AliveCount);
        Assert.Equal(0, harness.SecondZone.Spatial.Count);
        Assert.Equal(1, harness.Zone.Spatial.Count);
        Assert.Equal(secondRevisionBefore, harness.SecondZone.World.Revision);
        Assert.False(harness.Zone.World.Read<ZoneTransfer>(handle).HasTarget);
    }

    [Fact]
    public async Task A_disconnect_during_a_pending_zone_transfer_leaves_the_character_in_no_zone()
    {
        await using var harness = new OnlineServerHarness(
            contentSnapshot: BuildWarpContent(),
            withSecondZone: true);
        SessionActor actor = await harness.CompleteHandshakeAsync(TestContext.Current.CancellationToken);
        EntityHandle handle = actor.SpawnHandle;

        using (var write = harness.Zone.World.Write<Position>(handle))
        {
            write.Value = new Position(TestData.Map, WarpTile.ToWorldCenter(), Direction.Right);
        }

        using (var write = harness.Zone.World.Write<ZoneTransfer>(handle))
        {
            write.Value = new ZoneTransfer(
                SecondZone,
                SecondMapId,
                SecondSpawnTile,
                TransferState.Requested);
        }

        // The client drops before the tick boundary that would move the character to the second zone.
        await actor.DrainAsync(SessionCloseReason.ClientRequest, TestContext.Current.CancellationToken);
        _ = harness.Tick();

        EntityKey key = EntityKeyFor(harness.Character.Id);
        Assert.Equal(0, CountEntitiesWithKey(harness.Zone, key));
        Assert.Equal(0, CountEntitiesWithKey(harness.SecondZone!, key));
        Assert.Equal(0, harness.Zone.World.Entities.AliveCount);
        Assert.Equal(0, harness.SecondZone!.World.Entities.AliveCount);
        Assert.Equal(0, harness.Persistence.Roster.BoundCharacterCount);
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
                NetworkContract.HashFor(RpgShared.Model),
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
                versionMismatch ? NetworkContract.HashFor(RpgShared.Model) : ContentHash.FromUtf8("different-schema"),
                "crybits-test-client",
                harness.Content.Revision.Value,
                (ulong)ProtocolCapabilities.Snapshots),
            TestContext.Current.CancellationToken);

        var refusal = await harness.ReadControlAsync(TestContext.Current.CancellationToken);
        Assert.Equal(MessageIds.ProtocolError, refusal.MessageId);
        var error = Assert.IsType<ProtocolError>(refusal.Payload);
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
            NetworkContract.HashFor(RpgShared.Model),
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
            Assert.IsType<ProtocolError>(second.Payload).Code);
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
                NetworkContract.HashFor(RpgShared.Model),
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
            Assert.IsType<ProtocolError>(refusal.Payload).Code);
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
                NetworkContract.HashFor(RpgShared.Model),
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
            Assert.IsType<ProtocolError>(refusal.Payload).Code);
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
                NetworkContract.HashFor(RpgShared.Model),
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
    public async Task Zone_ready_does_not_mutate_world_spatial_or_party_state_before_a_tick()
    {
        await using var harness = new OnlineServerHarness();
        harness.SeedParty(harness.Character.Id, OtherCharacterId);
        OnlineServerHarness.OnlineClient client = await harness.ConnectClientAsync(
            TestContext.Current.CancellationToken);
        await harness.CompleteHandshakeOnAsync(
            client,
            TestContext.Current.CancellationToken,
            tickAfterReady: false);
        await Wait.UntilAsync(
            () => client.Actor.State == SessionState.EnteringZone,
            "the session to await its tick-boundary spawn");

        Assert.Equal(0, harness.Zone.World.Entities.AliveCount);
        Assert.Equal(0, harness.Zone.Spatial.Count);
        Assert.Equal(0, harness.Persistence.Roster.BoundCharacterCount);
        Assert.Equal(EntityHandle.None, client.Actor.SpawnHandle);
        Assert.Equal(1, harness.SpawnRequests.Count);

        harness.Tick();
        await Wait.UntilAsync(
            () => client.Actor.State == SessionState.Active,
            "the tick to spawn the character");

        Assert.True(harness.Zone.World.Entities.IsAlive(client.Actor.SpawnHandle));
        Assert.Equal(1, harness.Zone.Spatial.Count);
        Assert.Equal(1, harness.Persistence.Roster.BoundCharacterCount);
        Assert.Equal(0, harness.SpawnRequests.Count);

        // Entering brought the restored leader online, so the leader grace no longer runs.
        harness.Parties.Advance(new(PartyRules.DefaultLeaderOfflineGraceTicks * 10));
        Assert.Equal(1, harness.Parties.ActivePartyCount);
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
            new Move(alias.Value, 1, (byte)1, MovementMode.Walk),
            sequence: 1,
            TestContext.Current.CancellationToken);
        await Wait.UntilAsync(() => harness.Queue.Count > 0, "the move command to be queued by the actor");
        TickResult move = harness.Tick();

        Assert.Equal(1, move.CommandsAccepted);
        Assert.Equal(0, move.CommandsRejected);
        Assert.Contains(handle, harness.MoveProbe.Moved);
        Assert.Equal(new TilePosition(5, 5), harness.Zone.World.Read<Position>(handle).Tile);

        await harness.SendCommandAsync(
            MessageIds.ModuleCommand,
            ModuleFrames.Command(alias.Value, 2, new Attack(new EntityHandle(alias.Value, 1))),
            sequence: 2,
            TestContext.Current.CancellationToken);
        await Wait.UntilAsync(() => harness.Queue.Count > 0, "the attack command to be queued by the actor");
        TickResult attack = harness.Tick();

        Assert.Equal(1, attack.CommandsAccepted);
        Assert.Equal(0, attack.CommandsRejected);
        Assert.Contains(handle, harness.AttackProbe.Attacked);

        await actor.DrainAsync(SessionCloseReason.ClientRequest, TestContext.Current.CancellationToken);
        Assert.True(
            await harness.Persistence.Scheduler.FlushAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));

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
                NetworkContract.HashFor(RpgShared.Model),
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
            new Move(0, 1, (byte)1, MovementMode.Walk),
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
                var frame = CryBits.Networking.Framing.FrameCodec.Read(
                    new System.Buffers.ReadOnlySequence<byte>(entry.Payload));
                return frame.Success && frame.Header.MessageId == MessageIds.ProtocolError;
            });
    }

    [Theory]
    [InlineData("authenticate-before-hello")]
    [InlineData("select-before-auth-result")]
    [InlineData("zone-ready-before-selection")]
    [InlineData("duplicate-authenticate")]
    [InlineData("duplicate-selection")]
    [InlineData("duplicate-zone-ready-after-active")]
    public async Task Invalid_handshake_transitions_are_rejected_once(string scenario)
    {
        await using var harness = new OnlineServerHarness();
        OnlineServerHarness.OnlineClient client = await harness.ConnectClientAsync(
            TestContext.Current.CancellationToken);
        var hello = new ClientHello(
            new ProtocolVersion(1, 0),
            NetworkContract.HashFor(RpgShared.Model),
            "crybits-test-client",
            harness.Content.Revision.Value,
            (ulong)ProtocolCapabilities.Snapshots);

        switch (scenario)
        {
            case "authenticate-before-hello":
                await harness.SendHandshakeAsync(
                    client.Channel,
                    MessageIds.Authenticate,
                    new Authenticate(harness.Username, harness.Password, Guid.NewGuid()),
                    TestContext.Current.CancellationToken);
                break;

            case "select-before-auth-result":
                await SendHelloAndReadAsync(harness, client, hello);
                await harness.SendHandshakeAsync(
                    client.Channel,
                    MessageIds.SelectCharacter,
                    new SelectCharacter(harness.Character.Id),
                    TestContext.Current.CancellationToken);
                break;

            case "zone-ready-before-selection":
                await SendHelloAndReadAsync(harness, client, hello);
                await SendCredentialsAndReadAsync(harness, client);
                await harness.SendHandshakeAsync(
                    client.Channel,
                    MessageIds.ZoneReady,
                    new ZoneReady(TestData.Zone.Value, harness.Content.Revision.Value),
                    TestContext.Current.CancellationToken);
                break;

            case "duplicate-authenticate":
                await SendHelloAndReadAsync(harness, client, hello);
                await SendCredentialsAndReadAsync(harness, client);
                await harness.SendHandshakeAsync(
                    client.Channel,
                    MessageIds.Authenticate,
                    new Authenticate(harness.Username, harness.Password, Guid.CreateVersion7()),
                    TestContext.Current.CancellationToken);
                break;

            case "duplicate-selection":
                await SendHelloAndReadAsync(harness, client, hello);
                await SendCredentialsAndReadAsync(harness, client);
                await SelectAndReadManifestAsync(harness, client);
                await harness.SendHandshakeAsync(
                    client.Channel,
                    MessageIds.SelectCharacter,
                    new SelectCharacter(harness.Character.Id),
                    TestContext.Current.CancellationToken);
                break;

            case "duplicate-zone-ready-after-active":
                await harness.CompleteHandshakeOnAsync(client, TestContext.Current.CancellationToken);
                Assert.Equal(SessionState.Active, client.Actor.State);
                await harness.SendHandshakeAsync(
                    client.Channel,
                    MessageIds.ZoneReady,
                    new ZoneReady(TestData.Zone.Value, harness.Content.Revision.Value),
                    TestContext.Current.CancellationToken);
                break;

            default:
                throw new InvalidOperationException("Unknown scenario " + scenario + ".");
        }

        var refusal = await harness.ReadControlAsync(client.Channel, TestContext.Current.CancellationToken);
        Assert.Equal(MessageIds.ProtocolError, refusal.MessageId);
        Assert.Equal(
            (ushort)ProtocolErrorCode.InvalidState,
            Assert.IsType<ProtocolError>(refusal.Payload).Code);
        await Wait.UntilAsync(
            () => client.Actor.State == SessionState.Closed && client.Channel.CloseCount == 1,
            "the invalid transition to close once");
        Assert.Single(harness.SentControlMessageIds(client.Channel), id => id == MessageIds.ProtocolError);
    }

    [Fact]
    public async Task Zone_ready_with_wrong_revision_is_rejected()
    {
        await using var harness = new OnlineServerHarness();
        OnlineServerHarness.OnlineClient client = await harness.ConnectClientAsync(
            TestContext.Current.CancellationToken);
        await ReachZoneReadyAsync(harness, client);

        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.ZoneReady,
            new ZoneReady(TestData.Zone.Value, Guid.CreateVersion7()),
            TestContext.Current.CancellationToken);

        var refusal = await harness.ReadControlAsync(client.Channel, TestContext.Current.CancellationToken);
        Assert.Equal(
            (ushort)ProtocolErrorCode.ContentMismatch,
            Assert.IsType<ProtocolError>(refusal.Payload).Code);
        await Wait.UntilAsync(
            () => client.Actor.State == SessionState.Closed && client.Channel.CloseCount == 1,
            "the revision mismatch to close once");
        Assert.Equal(0, harness.Zone.World.Entities.AliveCount);
    }

    [Fact]
    public async Task Zone_ready_for_unknown_zone_is_refused_without_entering_the_world()
    {
        await using var harness = new OnlineServerHarness();
        OnlineServerHarness.OnlineClient client = await harness.ConnectClientAsync(
            TestContext.Current.CancellationToken);
        await ReachZoneReadyAsync(harness, client);

        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.ZoneReady,
            new ZoneReady(Guid.CreateVersion7(), harness.Content.Revision.Value),
            TestContext.Current.CancellationToken);

        var refusal = await harness.ReadControlAsync(client.Channel, TestContext.Current.CancellationToken);
        Assert.Equal(MessageIds.ProtocolError, refusal.MessageId);
        Assert.Equal(
            (ushort)ProtocolErrorCode.InvalidState,
            Assert.IsType<ProtocolError>(refusal.Payload).Code);
        await Wait.UntilAsync(
            () => client.Actor.State == SessionState.Closed && client.Channel.CloseCount == 1,
            "the unknown zone refusal to close once");
        Assert.Equal(SessionCloseReason.ProtocolViolation, client.Actor.CloseReason);
        Assert.Equal(EntityHandle.None, client.Actor.SpawnHandle);
        Assert.Equal(0, harness.Zone.World.Entities.AliveCount);
    }

    [Fact]
    public async Task Zone_ready_for_another_ready_zone_is_refused_without_entering_that_zone()
    {
        await using var harness = new OnlineServerHarness();
        var otherZone = new ZoneId(Guid.CreateVersion7());
        _ = harness.World.AdoptZone(ReplicationTestKit.NewZone(harness.Content, zoneId: otherZone));
        harness.Snapshots.MarkBaseline(otherZone);

        OnlineServerHarness.OnlineClient client = await harness.ConnectClientAsync(
            TestContext.Current.CancellationToken);
        await ReachZoneReadyAsync(harness, client);

        // The other zone is simulated and ready, but the character's saved map belongs to TestData.Zone.
        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.ZoneReady,
            new ZoneReady(otherZone.Value, harness.Content.Revision.Value),
            TestContext.Current.CancellationToken);

        var refusal = await harness.ReadControlAsync(client.Channel, TestContext.Current.CancellationToken);
        Assert.Equal(MessageIds.ProtocolError, refusal.MessageId);
        Assert.Equal(
            (ushort)ProtocolErrorCode.InvalidState,
            Assert.IsType<ProtocolError>(refusal.Payload).Code);
        await Wait.UntilAsync(
            () => client.Actor.State == SessionState.Closed && client.Channel.CloseCount == 1,
            "the other-zone refusal to close once");
        Assert.Equal(SessionCloseReason.ProtocolViolation, client.Actor.CloseReason);
        Assert.Equal(EntityHandle.None, client.Actor.SpawnHandle);
        Assert.Equal(0, harness.Zone.World.Entities.AliveCount);
        Assert.Equal(0, harness.World.FindZone(otherZone)!.World.Entities.AliveCount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Handshake_timeout_closes_once_in_pre_active_states(int state)
    {
        var timeouts = new SessionTimeoutOptions
        {
            ConnectingMilliseconds = 1_000,
            AuthenticatingMilliseconds = 1_000,
            SelectingCharacterMilliseconds = 1_000,
            LoadingContentMilliseconds = 1_000,
            EnteringZoneMilliseconds = 1_000,
            ActiveIdleMilliseconds = 60_000,
            DrainingMilliseconds = 5_000,
        };
        await using var harness = new OnlineServerHarness(timeouts: timeouts);
        OnlineServerHarness.OnlineClient client = await harness.ConnectClientAsync(
            TestContext.Current.CancellationToken);
        var hello = new ClientHello(
            new ProtocolVersion(1, 0),
            NetworkContract.HashFor(RpgShared.Model),
            "crybits-test-client",
            harness.Content.Revision.Value,
            (ulong)ProtocolCapabilities.Snapshots);

        if (state >= 1)
        {
            await SendHelloAndReadAsync(harness, client, hello);
        }

        if (state >= 2)
        {
            await SendCredentialsAndReadAsync(harness, client);
        }

        harness.Clock.Advance(5_000);

        var refusal = await harness.ReadControlAsync(client.Channel, TestContext.Current.CancellationToken);
        Assert.Equal(MessageIds.ProtocolError, refusal.MessageId);
        Assert.Equal(
            (ushort)ProtocolErrorCode.Timeout,
            Assert.IsType<ProtocolError>(refusal.Payload).Code);
        await Wait.UntilAsync(
            () => client.Actor.State == SessionState.Closed && client.Channel.CloseCount == 1,
            "the handshake timeout to close once");
        Assert.Equal(SessionCloseReason.Timeout, client.Actor.CloseReason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Peer_protocol_error_terminates_without_a_reply(bool active)
    {
        await using var harness = new OnlineServerHarness();
        OnlineServerHarness.OnlineClient client = await harness.ConnectClientAsync(
            TestContext.Current.CancellationToken);

        if (active)
        {
            await harness.CompleteHandshakeOnAsync(client, TestContext.Current.CancellationToken);
            Assert.Equal(SessionState.Active, client.Actor.State);
        }

        int replies = harness.SentControlMessageIds(client.Channel).Count;
        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.ProtocolError,
            new ProtocolError((ushort)ProtocolErrorCode.InvalidState, "peer terminated"),
            TestContext.Current.CancellationToken);

        await Wait.UntilAsync(
            () => client.Actor.State == SessionState.Closed && client.Channel.CloseCount == 1,
            "the peer protocol error to close once");
        Assert.Equal(SessionCloseReason.PeerProtocolError, client.Actor.CloseReason);
        Assert.Equal(replies, harness.SentControlMessageIds(client.Channel).Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Character_not_found_or_unowned_is_rejected(bool notOwned)
    {
        CryBits.Core.Results.Error error = notOwned
            ? CharacterErrors.NotOwnedError("The character belongs to another account.")
            : CharacterErrors.NotFoundError("The character does not exist.");
        await using var harness = new OnlineServerHarness(
            characters: new StubCharacterService(TestData.Character(), error));
        OnlineServerHarness.OnlineClient client = await harness.ConnectClientAsync(
            TestContext.Current.CancellationToken);
        var hello = new ClientHello(
            new ProtocolVersion(1, 0),
            NetworkContract.HashFor(RpgShared.Model),
            "crybits-test-client",
            harness.Content.Revision.Value,
            (ulong)ProtocolCapabilities.Snapshots);

        await SendHelloAndReadAsync(harness, client, hello);
        await SendCredentialsAndReadAsync(harness, client);
        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.SelectCharacter,
            new SelectCharacter(harness.Character.Id),
            TestContext.Current.CancellationToken);

        var refusal = await harness.ReadControlAsync(client.Channel, TestContext.Current.CancellationToken);
        Assert.Equal(
            (ushort)ProtocolErrorCode.CharacterNotFound,
            Assert.IsType<ProtocolError>(refusal.Payload).Code);
        await Wait.UntilAsync(
            () => client.Actor.State == SessionState.Closed && client.Channel.CloseCount == 1,
            "the character lookup refusal to close once");
        Assert.Equal(0, harness.Zone.World.Entities.AliveCount);
    }

    [Theory]
    [InlineData("malformed", (ushort)ProtocolErrorCode.BadFrame)]
    [InlineData("unknown", (ushort)ProtocolErrorCode.UnknownMessage)]
    [InlineData("wrong-channel", (ushort)ProtocolErrorCode.BadFrame)]
    public async Task Malformed_unknown_and_wrong_channel_handshake_frames_are_rejected(
        string scenario,
        ushort expectedCode)
    {
        await using var harness = new OnlineServerHarness();
        OnlineServerHarness.OnlineClient client = await harness.ConnectClientAsync(
            TestContext.Current.CancellationToken);

        switch (scenario)
        {
            case "malformed":
                await harness.SendRawAsync(
                    client.Channel,
                    ChannelKind.Control,
                    [1, 2, 3],
                    TestContext.Current.CancellationToken);
                break;

            case "unknown":
                await harness.SendRawAsync(
                    client.Channel,
                    ChannelKind.Control,
                    OnlineServerHarness.RawFrame(60_000, MessageChannel.Control, 0, [1]),
                    TestContext.Current.CancellationToken);
                break;

            case "wrong-channel":
                byte[] hello = harness.Frame(
                    MessageIds.ClientHello,
                    new ClientHello(
                        new ProtocolVersion(1, 0),
                        NetworkContract.HashFor(RpgShared.Model),
                        "crybits-test-client",
                        harness.Content.Revision.Value,
                        (ulong)ProtocolCapabilities.Snapshots),
                    MessageChannel.Control,
                    0);
                await harness.SendRawAsync(
                    client.Channel,
                    ChannelKind.Commands,
                    hello,
                    TestContext.Current.CancellationToken);
                break;

            default:
                throw new InvalidOperationException("Unknown scenario " + scenario + ".");
        }

        var refusal = await harness.ReadControlAsync(client.Channel, TestContext.Current.CancellationToken);
        Assert.Equal(MessageIds.ProtocolError, refusal.MessageId);
        Assert.Equal(expectedCode, Assert.IsType<ProtocolError>(refusal.Payload).Code);
        await Wait.UntilAsync(
            () => client.Actor.State == SessionState.Closed && client.Channel.CloseCount == 1,
            "the malformed handshake frame to close once");
        Assert.Equal(0, harness.Queue.Count);
        Assert.Equal(0, harness.Zone.World.Entities.AliveCount);
    }

    [Fact]
    public async Task Publishing_content_mid_handshake_is_rejected_at_zone_ready()
    {
        await using var harness = new OnlineServerHarness();
        OnlineServerHarness.OnlineClient client = await harness.ConnectClientAsync(
            TestContext.Current.CancellationToken);
        var hello = new ClientHello(
            new ProtocolVersion(1, 0),
            NetworkContract.HashFor(RpgShared.Model),
            "crybits-test-client",
            harness.Content.Revision.Value,
            (ulong)ProtocolCapabilities.Snapshots);
        await SendHelloAndReadAsync(harness, client, hello);
        await SendCredentialsAndReadAsync(harness, client);
        ContentManifest manifest = await SelectAndReadManifestAsync(harness, client);

        harness.Readiness.Publish(harness.Content.WithRevision(new ContentRevision(Guid.CreateVersion7())));

        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.ZoneReady,
            new ZoneReady(TestData.Zone.Value, manifest.ContentRevision),
            TestContext.Current.CancellationToken);

        var refusal = await harness.ReadControlAsync(client.Channel, TestContext.Current.CancellationToken);
        Assert.Equal(
            (ushort)ProtocolErrorCode.ContentMismatch,
            Assert.IsType<ProtocolError>(refusal.Payload).Code);
        await Wait.UntilAsync(
            () => client.Actor.State == SessionState.Closed && client.Channel.CloseCount == 1,
            "the mid-handshake content publish to close once");
        Assert.Equal(0, harness.Zone.World.Entities.AliveCount);
        Assert.Equal(0, harness.SpawnRequests.Count);
    }

    [Fact]
    public async Task Publishing_content_after_zone_ready_fails_the_tick_boundary_spawn()
    {
        await using var harness = new OnlineServerHarness();
        OnlineServerHarness.OnlineClient client = await harness.ConnectClientAsync(
            TestContext.Current.CancellationToken);
        await harness.CompleteHandshakeOnAsync(
            client,
            TestContext.Current.CancellationToken,
            tickAfterReady: false);
        await Wait.UntilAsync(
            () => client.Actor.State == SessionState.EnteringZone,
            "the session to await its tick-boundary spawn");

        harness.Readiness.Publish(harness.Content.WithRevision(new ContentRevision(Guid.CreateVersion7())));
        harness.Tick();

        var refusal = await harness.ReadControlAsync(client.Channel, TestContext.Current.CancellationToken);
        Assert.Equal(
            (ushort)ProtocolErrorCode.Internal,
            Assert.IsType<ProtocolError>(refusal.Payload).Code);
        await Wait.UntilAsync(
            () => client.Actor.State == SessionState.Closed && client.Channel.CloseCount == 1,
            "the changed-content spawn failure to close once");
        Assert.Equal(0, harness.Zone.World.Entities.AliveCount);
    }

    [Fact]
    public async Task Publishing_the_first_content_after_hello_is_rejected_instead_of_reusing_the_empty_revision()
    {
        await using var harness = new OnlineServerHarness(publishContent: false);
        OnlineServerHarness.OnlineClient client = await harness.ConnectClientAsync(
            TestContext.Current.CancellationToken);
        var hello = new ClientHello(
            new ProtocolVersion(1, 0),
            NetworkContract.HashFor(RpgShared.Model),
            "crybits-test-client",
            Guid.Empty,
            (ulong)ProtocolCapabilities.Snapshots);
        await SendHelloAndReadAsync(harness, client, hello);
        await SendCredentialsAndReadAsync(harness, client);
        ContentManifest manifest = await SelectAndReadManifestAsync(harness, client);
        Assert.Equal(Guid.Empty, manifest.ContentRevision);

        harness.Readiness.Publish(harness.Content);
        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.ZoneReady,
            new ZoneReady(TestData.Zone.Value, Guid.Empty),
            TestContext.Current.CancellationToken);

        var refusal = await harness.ReadControlAsync(client.Channel, TestContext.Current.CancellationToken);
        Assert.Equal(
            (ushort)ProtocolErrorCode.ContentMismatch,
            Assert.IsType<ProtocolError>(refusal.Payload).Code);
        await Wait.UntilAsync(
            () => client.Actor.State == SessionState.Closed && client.Channel.CloseCount == 1,
            "the first content publish to close once");
        Assert.Equal(0, harness.Zone.World.Entities.AliveCount);
    }

    [Fact]
    public async Task Zone_entry_wait_for_a_spawn_result_times_out_and_the_late_ticket_is_skipped()
    {
        var timeouts = new SessionTimeoutOptions
        {
            ConnectingMilliseconds = 10_000,
            AuthenticatingMilliseconds = 10_000,
            SelectingCharacterMilliseconds = 10_000,
            LoadingContentMilliseconds = 10_000,
            EnteringZoneMilliseconds = 1_000,
            ActiveIdleMilliseconds = 60_000,
            DrainingMilliseconds = 5_000,
        };
        await using var harness = new OnlineServerHarness(timeouts: timeouts);
        OnlineServerHarness.OnlineClient client = await harness.ConnectClientAsync(
            TestContext.Current.CancellationToken);
        await harness.CompleteHandshakeOnAsync(
            client,
            TestContext.Current.CancellationToken,
            tickAfterReady: false);
        await Wait.UntilAsync(
            () => client.Actor.State == SessionState.EnteringZone,
            "the session to await the tick-boundary spawn");
        Assert.Equal(1, harness.SpawnRequests.Count);

        harness.Clock.Advance(5_000);

        await Wait.UntilAsync(
            () => client.Actor.State == SessionState.Closed && client.Channel.CloseCount == 1,
            "the pending spawn wait to time out once");
        Assert.Equal(SessionCloseReason.Timeout, client.Actor.CloseReason);

        harness.Tick();
        Assert.Equal(0, harness.Zone.World.Entities.AliveCount);
        Assert.Equal(EntityHandle.None, client.Actor.SpawnHandle);
    }

    [Fact]
    public async Task A_second_session_cannot_load_or_delete_a_character_in_use_while_the_first_stays_active()
    {
        await using var harness = new OnlineServerHarness();
        OnlineServerHarness.OnlineClient first = await harness.ConnectClientAsync(
            TestContext.Current.CancellationToken);
        await harness.CompleteHandshakeOnAsync(first, TestContext.Current.CancellationToken);
        Assert.Equal(SessionState.Active, first.Actor.State);
        EntityHandle original = first.Actor.SpawnHandle;

        OnlineServerHarness.OnlineClient second = await harness.ConnectClientAsync(
            TestContext.Current.CancellationToken);
        await harness.SendHandshakeAsync(
            second.Channel,
            MessageIds.ClientHello,
            new ClientHello(
                new ProtocolVersion(1, 0),
                NetworkContract.HashFor(RpgShared.Model),
                "crybits-test-client",
                harness.Content.Revision.Value,
                (ulong)ProtocolCapabilities.Snapshots),
            TestContext.Current.CancellationToken);
        await harness.ReadControlAsync(second.Channel, TestContext.Current.CancellationToken);
        await harness.SendHandshakeAsync(
            second.Channel,
            MessageIds.Authenticate,
            new Authenticate(harness.Username, harness.Password, Guid.CreateVersion7()),
            TestContext.Current.CancellationToken);
        await harness.ReadControlAsync(second.Channel, TestContext.Current.CancellationToken);

        var deleted = await harness.Characters.DeleteAsync(
            harness.Account.Id, harness.Character.Id, TestContext.Current.CancellationToken);
        Assert.Equal(CharacterErrors.InUse, deleted.Error.Code);

        await harness.SendHandshakeAsync(
            second.Channel,
            MessageIds.SelectCharacter,
            new SelectCharacter(harness.Character.Id),
            TestContext.Current.CancellationToken);

        var refusal = await harness.ReadControlAsync(second.Channel, TestContext.Current.CancellationToken);
        Assert.Equal(
            (ushort)ProtocolErrorCode.InvalidState,
            Assert.IsType<ProtocolError>(refusal.Payload).Code);
        await Wait.UntilAsync(
            () => second.Actor.State == SessionState.Closed && second.Channel.CloseCount == 1,
            "the duplicate login to close once");

        Assert.Equal(SessionState.Active, first.Actor.State);
        Assert.Equal(original, first.Actor.SpawnHandle);
        Assert.True(harness.Zone.World.Entities.IsAlive(original));
        Assert.Equal(1, CountEntitiesWithKey(harness.Zone, EntityKeyFor(harness.Character.Id)));
    }

    [Fact]
    public async Task Reconnect_despawns_the_released_character_at_the_tick_boundary_and_spawns_a_new_handle()
    {
        await using var harness = new OnlineServerHarness();
        OnlineServerHarness.OnlineClient first = await harness.ConnectClientAsync(
            TestContext.Current.CancellationToken);
        await harness.CompleteHandshakeOnAsync(first, TestContext.Current.CancellationToken);
        EntityHandle original = first.Actor.SpawnHandle;
        Assert.Equal(SessionState.Active, first.Actor.State);

        await first.Actor.DrainAsync(SessionCloseReason.ClientRequest, TestContext.Current.CancellationToken);
        harness.Tick();

        Assert.False(harness.Zone.World.Entities.IsAlive(original));
        Assert.Equal(0, CountEntitiesWithKey(harness.Zone, EntityKeyFor(harness.Character.Id)));
        Assert.Equal(0, harness.Persistence.Roster.BoundCharacterCount);

        OnlineServerHarness.OnlineClient second = await harness.ConnectClientAsync(
            TestContext.Current.CancellationToken);
        await harness.CompleteHandshakeOnAsync(second, TestContext.Current.CancellationToken);

        Assert.Equal(SessionState.Active, second.Actor.State);
        Assert.NotEqual(EntityHandle.None, second.Actor.SpawnHandle);
        Assert.True(harness.Zone.World.Entities.IsAlive(second.Actor.SpawnHandle));
        Assert.Equal(1, CountEntitiesWithKey(harness.Zone, EntityKeyFor(harness.Character.Id)));
        Assert.Equal(1, harness.Zone.Spatial.Count);
        Assert.Equal(1, harness.Persistence.Roster.BoundCharacterCount);
    }

    [Fact]
    public async Task Concurrent_tick_loop_and_handshake_spawn_only_on_the_tick_thread()
    {
        var spawner = new ThreadRecordingSpawnerFactory();
        await using var harness = new OnlineServerHarness(
            spawnerFactory: parties => spawner.Create(parties));

        var tickThread = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stopping = new CancellationTokenSource();
        Task ticks = Task.Factory.StartNew(
            () =>
            {
                tickThread.SetResult(Environment.CurrentManagedThreadId);
                while (!stopping.IsCancellationRequested)
                {
                    harness.Tick();
                    Thread.Sleep(1);
                }
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

        int tickThreadId = await tickThread.Task.WaitAsync(TestContext.Current.CancellationToken);
        try
        {
            OnlineServerHarness.OnlineClient client = await harness.ConnectClientAsync(
                TestContext.Current.CancellationToken);
            await harness.CompleteHandshakeOnAsync(
                client,
                TestContext.Current.CancellationToken,
                tickAfterReady: false,
                waitForSpawnTicket: false);
            await Wait.UntilAsync(
                () => client.Actor.State is SessionState.Active or SessionState.Closed,
                "the concurrent tick loop to spawn and activate the character");

            Assert.Equal(SessionState.Active, client.Actor.State);
            Assert.NotEqual(EntityHandle.None, client.Actor.SpawnHandle);
            Assert.True(harness.Zone.World.Entities.IsAlive(client.Actor.SpawnHandle));
            Assert.Single(spawner.ThreadIds);
            Assert.Equal(tickThreadId, spawner.ThreadIds.Single());
        }
        finally
        {
            stopping.Cancel();
            await ticks.WaitAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Tick_boundary_spawn_binds_persistence_once_before_the_observer_registers()
    {
        await using var harness = new OnlineServerHarness();
        OnlineServerHarness.OnlineClient client = await harness.ConnectClientAsync(
            TestContext.Current.CancellationToken);
        await harness.CompleteHandshakeOnAsync(client, TestContext.Current.CancellationToken);

        Assert.Equal(SessionState.Active, client.Actor.State);
        Assert.Equal(1, harness.Persistence.Roster.BoundCharacterCount);

        harness.Tick();
        Assert.Equal(1, harness.Host.ObserverCount);
        Assert.Equal(1, harness.Persistence.Roster.BoundCharacterCount);
    }

    private static async Task SendHelloAndReadAsync(
        OnlineServerHarness harness,
        OnlineServerHarness.OnlineClient client,
        ClientHello hello)
    {
        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.ClientHello,
            hello,
            TestContext.Current.CancellationToken);
        var reply = await harness.ReadControlAsync(client.Channel, TestContext.Current.CancellationToken);
        Assert.Equal(MessageIds.ServerHello, reply.MessageId);
    }

    private static async Task SendCredentialsAndReadAsync(
        OnlineServerHarness harness,
        OnlineServerHarness.OnlineClient client)
    {
        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.Authenticate,
            new Authenticate(
                harness.Username,
                harness.Password,
                Guid.Parse("a0000000-0000-4000-8000-000000000001")),
            TestContext.Current.CancellationToken);
        var reply = await harness.ReadControlAsync(client.Channel, TestContext.Current.CancellationToken);
        Assert.Equal(MessageIds.AuthResult, reply.MessageId);
    }

    private static async Task<ContentManifest> SelectAndReadManifestAsync(
        OnlineServerHarness harness,
        OnlineServerHarness.OnlineClient client)
    {
        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.SelectCharacter,
            new SelectCharacter(harness.Character.Id),
            TestContext.Current.CancellationToken);
        var reply = await harness.ReadControlAsync(client.Channel, TestContext.Current.CancellationToken);
        Assert.Equal(MessageIds.ContentManifest, reply.MessageId);
        return Assert.IsType<ContentManifest>(reply.Payload);
    }

    private static async Task ReachZoneReadyAsync(
        OnlineServerHarness harness,
        OnlineServerHarness.OnlineClient client)
    {
        var hello = new ClientHello(
            new ProtocolVersion(1, 0),
            NetworkContract.HashFor(RpgShared.Model),
            "crybits-test-client",
            harness.Content.Revision.Value,
            (ulong)ProtocolCapabilities.Snapshots);
        await SendHelloAndReadAsync(harness, client, hello);
        await SendCredentialsAndReadAsync(harness, client);
        await SelectAndReadManifestAsync(harness, client);
        await Task.Delay(10, TestContext.Current.CancellationToken);
    }

    private static int CountEntitiesWithKey(ZoneState zone, EntityKey key)
    {
        var count = 0;
        foreach (var handle in zone.World.Entities.Alive())
        {
            if (zone.World.Entities.Key(handle).Equals(key))
            {
                count++;
            }
        }

        return count;
    }

    private sealed class ThreadRecordingSpawnerFactory
    {
        public List<int> ThreadIds { get; } = [];

        public ICharacterSpawner Create(PartyRegistry parties) =>
            new ThreadRecordingSpawner(new CharacterSpawner(parties), ThreadIds);
    }

    private static ContentSnapshot BuildWarpContent()
    {
        ContentSnapshot basic = OnlineServerHarness.BuildContent();
        MapContent source = basic.Maps.Get(TestData.Map);
        MapDefinition sourceDefinition = source.Definition with
        {
            Warps =
            [
                new WarpEdge(
                    WarpTile,
                    new WarpTarget(SecondMapId, SecondSpawnTile, Direction.Right)),
            ],
        };
        MapDefinition secondDefinition = source.Definition with
        {
            Id = SecondMapId,
            Zone = SecondZone,
            Warps = [],
        };

        return new ContentSnapshot(
            basic.Revision,
            basic.SchemaVersion,
            basic.Definitions,
            new MapCatalog(
            [
                new MapContent(sourceDefinition, source.Chunks),
                new MapContent(secondDefinition, source.Chunks),
            ]),
            basic.Assets,
            basic.Rules,
            basic.Localization);
    }

    private sealed class MissingCombatSpawner(ICharacterSpawner inner) : ICharacterSpawner
    {
        public Result<EntityHandle> Spawn(
            ZoneState zone,
            ContentSnapshot content,
            CharacterSpawnRequest spawn,
            Tick tick = default)
        {
            Result<EntityHandle> result = inner.Spawn(zone, content, spawn, tick);

            if (result.IsSuccess)
            {
                _ = zone.World.Remove<AttackState>(result.Value);
            }

            return result;
        }
    }

    private sealed class ThreadRecordingSpawner : ICharacterSpawner
    {
        private readonly ICharacterSpawner _inner;
        private readonly List<int> _threadIds;

        public ThreadRecordingSpawner(ICharacterSpawner inner, List<int> threadIds)
        {
            _inner = inner;
            _threadIds = threadIds;
        }

        public CryBits.Core.Results.Result<EntityHandle> Spawn(
            ZoneState zone,
            CryBits.Content.Catalogs.ContentSnapshot content,
            CharacterSpawnRequest spawn,
            CryBits.Core.Time.Tick tick = default)
        {
            lock (_threadIds)
            {
                _threadIds.Add(Environment.CurrentManagedThreadId);
            }

            return _inner.Spawn(zone, content, spawn, tick);
        }
    }

    private static EntityKey EntityKeyFor(Guid characterId) => new(characterId);
}
