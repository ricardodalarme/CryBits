using CryBits.Contracts.Combat;
using CryBits.Contracts.Common;
using CryBits.Contracts.Maps;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Spawning;
using CryBits.Simulation.Death;
using CryBits.Simulation.Progression;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Snapshots;
using CryBits.Server.Replication;
using CryBits.Server.Sessions;
using CryBits.Server.Tests.Replication;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.Logging;
using VitalsComponent = CryBits.Contracts.Vitals.VitalPools;

namespace CryBits.Server.Tests.Integration;

/// <summary>
/// Covers a player who dies on a map of one zone and respawns at a class start that belongs to another
/// zone: the host transfers the character between ticks and the target zone completes the respawn.
/// </summary>
public sealed class RespawnZoneTransferTests
{
    // The harness server ticks at 30 Hz.
    private const int RespawnDelayTicks = CryBits.Content.Rules.DeathRules.DefaultRespawnSeconds * 30;

    private static readonly ZoneId SecondZone = new(Guid.Parse("12121212-1212-1212-1212-121212121212"));
    private static readonly ZoneId MissingZone = new(Guid.Parse("13131313-1313-1313-1313-131313131313"));
    private static readonly MapId SecondMapId = new(Guid.Parse("a2000000-0000-4000-8000-000000000001"));
    private static readonly MapId MissingMapId = new(Guid.Parse("a3000000-0000-4000-8000-000000000001"));
    private static readonly MapId VillageOtherMapId = new(Guid.Parse("a4000000-0000-4000-8000-000000000001"));
    private static readonly TilePosition WarpTile = new(6, 6);
    private static readonly TilePosition SecondSpawnTile = new(2, 2);
    private static readonly TilePosition VillageStart = new(4, 5);
    private static readonly TilePosition DistantRespawnTile = new(VillageStart.X + 2, VillageStart.Y);
    private static readonly EntityKey WitnessKey = new(Guid.Parse("b1000000-0000-4000-8000-0000000000aa"));

    [Fact]
    public async Task A_maps_return_place_in_another_zone_is_where_the_player_comes_back()
    {
        var back = new WarpTarget(TestData.Map, DistantRespawnTile, Direction.Left);
        ContentSnapshot content = BuildContent(wildsDeath: new MapDeathRule(Respawn: back));
        await using var harness = new OnlineServerHarness(
            contentSnapshot: content,
            withSecondZone: true,
            systems: [new LevelingSystem(), new DeathSystem()]);
        SessionActor actor = await harness.CompleteHandshakeAsync(TestContext.Current.CancellationToken);
        harness.Tick();
        EntityKey key = harness.Zone.World.Entities.Key(actor.SpawnHandle);
        await EnterWildsAsync(harness, actor, actor.SpawnHandle);
        EntityHandle wildsHandle = FindByKey(harness.SecondZone!, key);

        using (var write = harness.SecondZone!.World.Write<VitalsComponent>(wildsHandle))
        {
            write.Value = write.Value with { Hp = 0 };
        }

        harness.Tick();
        TickUntilRespawn(harness);
        harness.Tick();

        var position = harness.Zone.World.Read<Position>(FindByKey(harness.Zone, key));
        Assert.Equal(back.Map, position.Map);
        Assert.Equal(back.Position, position.Tile);
        Assert.Equal(back.Facing, position.Facing);
    }

    [Fact]
    public async Task A_player_who_dies_in_the_wilds_respawns_in_the_village_zone_and_is_replicated_there()
    {
        ContentSnapshot content = BuildContent();
        await using var harness = new OnlineServerHarness(
            contentSnapshot: content,
            withSecondZone: true,
            systems: [new LevelingSystem(), new DeathSystem()]);

        SessionActor actor = await harness.CompleteHandshakeAsync(TestContext.Current.CancellationToken);
        EntityHandle villageHandleBefore = actor.SpawnHandle;
        harness.Tick();

        EntityKey key = harness.Zone.World.Entities.Key(villageHandleBefore);
        await EnterWildsAsync(harness, actor, villageHandleBefore);

        Assert.Equal(SecondZone, actor.Observer.Zone);
        Assert.Equal(0, harness.Zone.World.Entities.AliveCount);
        Assert.Equal(1, harness.SecondZone!.World.Entities.AliveCount);
        EntityHandle wildsHandle = FindByKey(harness.SecondZone, key);
        Assert.NotEqual(EntityHandle.None, wildsHandle);

        EntityHandle witness = ReplicationTestKit.NewPlayer(harness.Zone, 7, 5, "Villager", WitnessKey);
        Position witnessFrom = harness.Zone.World.Read<Position>(witness);
        Position witnessTo = witnessFrom with { Map = TestData.Map, World = new TilePosition(7, 5).ToWorldCenter() };
        harness.Zone.Spatial.Move(witness, witnessFrom, witnessTo, collidable: false);
        using (var write = harness.Zone.World.Write<Position>(witness))
        {
            write.Value = witnessTo;
        }

        using (var write = harness.SecondZone.World.Write<VitalsComponent>(wildsHandle))
        {
            var current = write.Value;
            write.Value = current with { Hp = 0 };
        }

        // Death schedules the respawn ledger on the next tick.
        harness.Tick();
        Assert.True(harness.SecondZone.World.Has<Spawn>(wildsHandle));
        Assert.False(harness.SecondZone.World.Read<ZoneTransfer>(wildsHandle).HasTarget);

        // The respawn tick requests the transfer without moving the corpse onto the village map.
        TickUntilRespawn(harness);
        var pending = harness.SecondZone.World.Read<ZoneTransfer>(wildsHandle);
        Assert.True(pending.HasTarget);
        Assert.Equal(TestData.Zone, pending.TargetZone);
        Assert.Equal(TestData.Map, pending.TargetMap);
        Assert.Equal(VillageStart, pending.TargetPosition);
        Assert.Equal(SecondMapId, harness.SecondZone.World.Read<Position>(wildsHandle).Map);
        Assert.Equal(0, harness.SecondZone.World.Read<VitalsComponent>(wildsHandle).Hp);
        Assert.Equal(SecondZone, actor.Observer.Zone);

        // The host moves the character between ticks; the target zone completes the respawn on arrival.
        harness.Tick();

        Assert.Equal(TestData.Zone, actor.Observer.Zone);
        Assert.Equal(0, harness.SecondZone.World.Entities.AliveCount);
        Assert.Equal(0, harness.SecondZone.Spatial.Count);
        Assert.Equal(2, harness.Zone.World.Entities.AliveCount);

        EntityHandle villageHandle = FindByKey(harness.Zone, key);
        Assert.NotEqual(EntityHandle.None, villageHandle);
        Assert.True(harness.Zone.World.Entities.IsAlive(witness));
        Assert.NotEqual(EntityHandle.None, witness);

        var position = harness.Zone.World.Read<Position>(villageHandle);
        Assert.Equal(TestData.Map, position.Map);
        Assert.Equal(VillageStart, position.Tile);
        Assert.Equal(Direction.Down, position.Facing);

        var respawnedVitals = harness.Zone.World.Read<VitalsComponent>(villageHandle);
        Assert.Equal(respawnedVitals.MaxHp, respawnedVitals.Hp);
        Assert.Equal(respawnedVitals.MaxMp, respawnedVitals.Mp);
        Assert.False(respawnedVitals.IsDead);
        Assert.False(harness.Zone.World.Has<Spawn>(villageHandle));
        Assert.False(harness.Zone.World.Read<ZoneTransfer>(villageHandle).HasTarget);

        Assert.Equal(1, harness.Host.ObserverCount);
        Assert.Equal(1, harness.Persistence.Roster.BoundCharacterCount);
        Assert.True(harness.Host.Observers.TryGetEmitter(actor.Id, out _));
        Assert.True(harness.Host.Replicator.TryGetBuilder(TestData.Zone, out SnapshotBuilder villageBuilder));
        Assert.True(harness.Host.Replicator.TryGetBuilder(SecondZone, out SnapshotBuilder wildsBuilder));
        Assert.True(villageBuilder.TryGetLedger(actor.Id, out _));
        Assert.False(wildsBuilder.TryGetLedger(actor.Id, out _));

        // The client receives a village-zone keyframe that carries the respawned player and the village
        // entities, not a wilds-zone snapshot with the village map written into it.
        byte[] payload = harness.Channel!.Sent
            .Where(entry => entry.Channel == ChannelKind.Snapshots)
            .Select(entry => entry.Payload)
            .Last();
        SnapshotReadResult snapshot = SnapshotCodec.Read(new ReadOnlySequence<byte>(payload));

        Assert.True(snapshot.Success, snapshot.Error?.Detail);
        Assert.Equal(TestData.Zone, snapshot.Header.Zone);
        Assert.NotEqual(SnapshotFlags.None, snapshot.Header.Flags & SnapshotFlags.Keyframe);
        Assert.Contains(snapshot.Spawns, spawn => spawn.Key == WitnessKey);
        EntitySpawnSnapshot playerSpawn = Assert.Single(snapshot.Spawns, spawn => spawn.Key == key);
        Assert.Equal(EntityKind.Player, playerSpawn.Kind);
        Assert.True(TryReadPositionComponent(playerSpawn.Components.Span, out Position replicated));
        Assert.Equal(VillageStart, replicated.Tile);
        Assert.Equal(Direction.Down, replicated.Facing);

        // The transfer is completed once: a later tick does not move the character again or re-spawn it.
        harness.Tick();
        Assert.Equal(TestData.Zone, actor.Observer.Zone);
        Assert.Equal(2, harness.Zone.World.Entities.AliveCount);
        Assert.Equal(0, harness.SecondZone.World.Entities.AliveCount);
        Assert.False(harness.Zone.World.Has<Spawn>(villageHandle));
        Assert.False(harness.Zone.World.Read<ZoneTransfer>(villageHandle).HasTarget);
    }

    [Fact]
    public async Task A_cross_zone_respawn_whose_target_zone_is_missing_leaves_the_corpse_safe()
    {
        ContentSnapshot content = BuildContent(classStartMap: MissingMapId, includeMissingMap: true);
        var loggerFactory = new RecordingLoggerFactory();
        await using var harness = new OnlineServerHarness(
            contentSnapshot: content,
            withSecondZone: true,
            systems: [new LevelingSystem(), new DeathSystem()],
            loggerFactory: loggerFactory);

        SessionActor actor = await harness.CompleteHandshakeAsync(TestContext.Current.CancellationToken);
        EntityHandle villageHandle = actor.SpawnHandle;
        harness.Tick();

        EntityKey key = harness.Zone.World.Entities.Key(villageHandle);
        await EnterWildsAsync(harness, actor, villageHandle);

        EntityHandle wildsHandle = FindByKey(harness.SecondZone!, key);
        using (var write = harness.SecondZone!.World.Write<VitalsComponent>(wildsHandle))
        {
            var current = write.Value;
            write.Value = current with { Hp = 0 };
        }

        // The death tick schedules the ledger; the respawn tick requests a transfer to the missing zone.
        harness.Tick();
        TickUntilRespawn(harness);

        var pending = harness.SecondZone.World.Read<ZoneTransfer>(wildsHandle);
        Assert.True(pending.HasTarget);
        Assert.Equal(MissingZone, pending.TargetZone);
        Assert.Equal(MissingMapId, pending.TargetMap);
        Assert.Equal(VillageStart, pending.TargetPosition);
        ulong revision = harness.SecondZone.World.Revision;

        harness.Tick();
        harness.Tick();
        harness.Tick();

        // The unavailable zone leaves the request pending instead of clearing and rewriting it each tick.
        Assert.Equal(revision, harness.SecondZone.World.Revision);
        Assert.Equal(pending, harness.SecondZone.World.Read<ZoneTransfer>(wildsHandle));
        string[] warnings =
        [
            .. loggerFactory.Messages.Where(
                message => message.Contains("target zone or content is not ready", StringComparison.Ordinal)),
        ];
        Assert.Single(warnings);

        Assert.Equal(SecondZone, actor.Observer.Zone);
        Assert.Equal(SessionState.Active, actor.State);
        Assert.True(harness.SecondZone.World.Entities.IsAlive(wildsHandle));
        Assert.Equal(SecondMapId, harness.SecondZone.World.Read<Position>(wildsHandle).Map);
        Assert.Equal(0, harness.SecondZone.World.Read<VitalsComponent>(wildsHandle).Hp);
        Assert.True(harness.SecondZone.World.Has<Spawn>(wildsHandle));
        Assert.Equal(1, harness.SecondZone.Spatial.Count);
        harness.SecondZone.Spatial.Validate(harness.SecondZone.World);
        Assert.Equal(0, harness.Zone.World.Entities.AliveCount);
        Assert.Equal(0, harness.Zone.Spatial.Count);
        Assert.Equal(1, harness.Host.ObserverCount);
        Assert.Equal(1, harness.Persistence.Roster.BoundCharacterCount);
    }

    [Fact]
    public async Task A_character_killed_while_lingering_respawns_in_the_other_zone_and_leaves()
    {
        ContentSnapshot content = BuildContent();
        await using var harness = new OnlineServerHarness(
            contentSnapshot: content,
            withSecondZone: true,
            systems: [new LevelingSystem(), new DeathSystem()]);
        CancellationToken ct = TestContext.Current.CancellationToken;

        SessionActor actor = await harness.CompleteHandshakeAsync(ct);
        EntityHandle village = actor.SpawnHandle;
        harness.Tick();
        EntityKey key = harness.Zone.World.Entities.Key(village);
        await EnterWildsAsync(harness, actor, village);
        EntityHandle wilds = FindByKey(harness.SecondZone!, key);
        using (var write = harness.SecondZone!.World.Write<AttackState>(wilds))
        {
            write.Value = write.Value with { FightUntilTick = long.MaxValue };
        }

        Assert.True(actor.TryEnqueue(new SessionMessage.Disconnect(SessionCloseReason.ClientRequest)));
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!actor.HasDisconnected && DateTime.UtcNow < deadline)
        {
            await Task.Delay(5, ct);
        }

        harness.Tick();
        using (var write = harness.SecondZone.World.Write<VitalsComponent>(wilds))
        {
            write.Value = write.Value with { Hp = 0 };
        }

        // The corpse stays for the respawn delay, then travels.
        for (var tick = 0; tick < (CryBits.Content.Rules.DeathRules.DefaultRespawnSeconds * 30) + 8; tick++)
        {
            harness.Tick();
        }

        Assert.Equal(0, harness.SecondZone.World.Entities.AliveCount);
        Assert.Equal(0, harness.Zone.World.Entities.AliveCount);
        Assert.True(await harness.Persistence.Scheduler.FlushAsync(cancellationToken: ct));
        var stored = harness.CharactersRepository.Characters[harness.Character.Id].State;
        Assert.Equal(TestData.Map, stored.Map);
        Assert.Equal(stored.Vitals.MaxHp, stored.Vitals.Hp);
    }

    /// <summary>
    /// A pending respawn whose destination tile is more than one tile from the class start stays in the
    /// source zone and is re-requested at the class start on the same tick.
    /// </summary>
    [Fact]
    public async Task A_pending_respawn_to_a_distant_tile_stays_in_the_source_zone()
    {
        ContentSnapshot content = BuildContent(includeInvalidRespawnWarps: true);
        await using var harness = new OnlineServerHarness(
            contentSnapshot: content,
            withSecondZone: true,
            systems: [new LevelingSystem(), new DeathSystem()]);

        (SessionActor actor, EntityKey key, EntityHandle wildsHandle) =
            await KillPlayerInWildsAsync(harness, TestContext.Current.CancellationToken);
        Position before = harness.SecondZone!.World.Read<Position>(wildsHandle);
        Assert.Equal(SecondMapId, before.Map);

        // The guard accepts only the class start or its four cardinal neighbours; a distant tile is forged.
        using (var write = harness.SecondZone.World.Write<ZoneTransfer>(wildsHandle))
        {
            write.Value = new ZoneTransfer(
                TestData.Zone,
                TestData.Map,
                DistantRespawnTile,
                TransferState.Requested);
        }

        harness.Tick();

        AssertStayedInSourceAndReRequested(harness, actor, wildsHandle, key, before);
        AssertReRequestedClassStart(harness.SecondZone.World.Read<ZoneTransfer>(wildsHandle));

        // The re-requested transfer still carries the character to the class start on the next tick.
        harness.Tick();
        AssertRespawnedInVillage(harness, actor, key);
    }

    /// <summary>
    /// A pending respawn naming a map of the target zone that is not the class start map stays in the
    /// source zone and is re-requested at the class start on the same tick.
    /// </summary>
    [Fact]
    public async Task A_pending_respawn_to_another_map_of_the_target_zone_stays_in_the_source_zone()
    {
        ContentSnapshot content = BuildContent(includeInvalidRespawnWarps: true);
        await using var harness = new OnlineServerHarness(
            contentSnapshot: content,
            withSecondZone: true,
            systems: [new LevelingSystem(), new DeathSystem()]);

        (SessionActor actor, EntityKey key, EntityHandle wildsHandle) =
            await KillPlayerInWildsAsync(harness, TestContext.Current.CancellationToken);
        Position before = harness.SecondZone!.World.Read<Position>(wildsHandle);
        Assert.Equal(SecondMapId, before.Map);

        // The map belongs to the target zone but is not the class start map.
        using (var write = harness.SecondZone.World.Write<ZoneTransfer>(wildsHandle))
        {
            write.Value = new ZoneTransfer(
                TestData.Zone,
                VillageOtherMapId,
                VillageStart,
                TransferState.Requested);
        }

        harness.Tick();

        AssertStayedInSourceAndReRequested(harness, actor, wildsHandle, key, before);
        AssertReRequestedClassStart(harness.SecondZone.World.Read<ZoneTransfer>(wildsHandle));

        harness.Tick();
        AssertRespawnedInVillage(harness, actor, key);
    }

    [Fact]
    public async Task A_warp_area_to_a_map_of_another_zone_moves_the_player_there()
    {
        ContentSnapshot content = BuildContent(warpByArea: true);
        await using var harness = new OnlineServerHarness(
            contentSnapshot: content,
            withSecondZone: true);

        SessionActor actor = await harness.CompleteHandshakeAsync(TestContext.Current.CancellationToken);
        EntityHandle handle = actor.SpawnHandle;
        harness.Tick();
        EntityKey key = harness.Zone.World.Entities.Key(handle);

        // The request the map area system writes for a player standing in the area.
        await EnterWildsAsync(harness, actor, handle);

        Position arrived = harness.SecondZone!.World.Read<Position>(FindByKey(harness.SecondZone, key));
        Assert.Equal(SecondMapId, arrived.Map);
        Assert.Equal(SecondSpawnTile, arrived.Tile);
        Assert.Equal(Direction.Right, arrived.Facing);
    }

    [Fact]
    public async Task Someone_who_takes_a_door_to_another_zone_is_shown_appearing()
    {
        await using var harness = new OnlineServerHarness(
            contentSnapshot: BuildContent(warpByArea: true, appearing: true),
            withSecondZone: true);
        SessionActor actor = await harness.CompleteHandshakeAsync(TestContext.Current.CancellationToken);
        EntityHandle handle = actor.SpawnHandle;
        harness.Tick();

        await EnterWildsAsync(harness, actor, handle);
        for (var tick = 0; tick < 12; tick++)
        {
            harness.Tick();
        }

        var cue = Assert.Single(harness.Channel!.Sent, entry => IsVisualCue(entry.Payload));
        Assert.Equal(ChannelKind.Control, cue.Channel);
    }

    private static bool IsVisualCue(byte[] payload) =>
        FrameCodec.Read(new ReadOnlySequence<byte>(payload)) is { Success: true } read
        && read.Header.MessageId == MessageIds.VisualCue;

    private static async Task<(SessionActor Actor, EntityKey Key, EntityHandle WildsHandle)> KillPlayerInWildsAsync(
        OnlineServerHarness harness,
        CancellationToken cancellationToken)
    {
        SessionActor actor = await harness.CompleteHandshakeAsync(cancellationToken);
        EntityHandle villageHandle = actor.SpawnHandle;
        harness.Tick();

        EntityKey key = harness.Zone.World.Entities.Key(villageHandle);
        await EnterWildsAsync(harness, actor, villageHandle);

        EntityHandle wildsHandle = FindByKey(harness.SecondZone!, key);
        Assert.NotEqual(EntityHandle.None, wildsHandle);
        using (var write = harness.SecondZone!.World.Write<VitalsComponent>(wildsHandle))
        {
            var current = write.Value;
            write.Value = current with { Hp = 0 };
        }

        // Death schedules the respawn ledger on the next tick.
        harness.Tick();
        Assert.True(harness.SecondZone.World.Has<Spawn>(wildsHandle));

        // Stop one tick short of the respawn, so a test can change the request before it is due.
        for (var tick = 1; tick < RespawnDelayTicks; tick++)
        {
            harness.Tick();
        }

        return (actor, key, wildsHandle);
    }

    private static void TickUntilRespawn(OnlineServerHarness harness)
    {
        for (var tick = 0; tick < RespawnDelayTicks; tick++)
        {
            harness.Tick();
        }
    }

    private static void AssertStayedInSourceAndReRequested(
        OnlineServerHarness harness,
        SessionActor actor,
        EntityHandle wildsHandle,
        EntityKey key,
        Position before)
    {
        Assert.Equal(SecondZone, actor.Observer.Zone);
        Assert.True(harness.SecondZone!.World.Entities.IsAlive(wildsHandle));
        Assert.Equal(1, harness.SecondZone.World.Entities.AliveCount);
        Assert.Equal(0, harness.Zone.World.Entities.AliveCount);
        Assert.Equal(before, harness.SecondZone.World.Read<Position>(wildsHandle));
        Assert.Equal(0, harness.SecondZone.World.Read<VitalsComponent>(wildsHandle).Hp);
        Assert.True(harness.SecondZone.World.Has<Spawn>(wildsHandle));
        Assert.Equal(1, harness.SecondZone.Spatial.Count);
        harness.SecondZone.Spatial.Validate(harness.SecondZone.World);
        Assert.Equal(0, harness.Zone.Spatial.Count);
        Assert.NotEqual(EntityHandle.None, FindByKey(harness.SecondZone, key));
        Assert.Equal(EntityHandle.None, FindByKey(harness.Zone, key));
    }

    private static void AssertReRequestedClassStart(ZoneTransfer transfer)
    {
        Assert.True(transfer.HasTarget);
        Assert.Equal(TestData.Zone, transfer.TargetZone);
        Assert.Equal(TestData.Map, transfer.TargetMap);
        Assert.Equal(VillageStart, transfer.TargetPosition);
        Assert.Equal(TransferState.Requested, transfer.State);
    }

    private static void AssertRespawnedInVillage(
        OnlineServerHarness harness,
        SessionActor actor,
        EntityKey key)
    {
        Assert.Equal(TestData.Zone, actor.Observer.Zone);
        Assert.Equal(0, harness.SecondZone!.World.Entities.AliveCount);
        Assert.Equal(0, harness.SecondZone.Spatial.Count);
        EntityHandle villageHandle = FindByKey(harness.Zone, key);
        Assert.NotEqual(EntityHandle.None, villageHandle);
        Position respawned = harness.Zone.World.Read<Position>(villageHandle);
        Assert.Equal(TestData.Map, respawned.Map);
        Assert.Equal(VillageStart, respawned.Tile);
        Assert.Equal(Direction.Down, respawned.Facing);
        Assert.True(harness.Zone.World.Entities.IsAlive(villageHandle));
        Assert.False(harness.Zone.World.Has<Spawn>(villageHandle));
        Assert.False(harness.Zone.World.Read<ZoneTransfer>(villageHandle).HasTarget);
    }

    private static async Task EnterWildsAsync(
        OnlineServerHarness harness,
        SessionActor actor,
        EntityHandle handle)
    {
        Position previous = harness.Zone.World.Read<Position>(handle);
        Position to = previous with { World = WarpTile.ToWorldCenter() };
        harness.Zone.Spatial.Move(handle, previous, to, collidable: false);
        using (var write = harness.Zone.World.Write<Position>(handle))
        {
            write.Value = to;
        }

        using (var write = harness.Zone.World.Write<ZoneTransfer>(handle))
        {
            write.Value = new ZoneTransfer(
                SecondZone,
                SecondMapId,
                SecondSpawnTile,
                TransferState.Requested);
        }

        harness.Tick();
        Assert.Equal(SecondZone, actor.Observer.Zone);
    }

    private static EntityHandle FindByKey(ZoneState zone, EntityKey key)
    {
        foreach (var handle in zone.World.Entities.Alive())
        {
            if (zone.World.Entities.Key(handle).Equals(key))
            {
                return handle;
            }
        }

        return EntityHandle.None;
    }

    private static bool TryReadPositionComponent(ReadOnlySpan<byte> components, out Position position)
    {
        var offset = 0;
        while (components.Length - offset >= 4)
        {
            ushort id = BinaryPrimitives.ReadUInt16LittleEndian(components[offset..]);
            ushort length = BinaryPrimitives.ReadUInt16LittleEndian(components[(offset + 2)..]);
            ReadOnlySpan<byte> body = components.Slice(offset + 4, length);
            if (id == SnapshotComponentId.Position)
            {
                return SnapshotComponentBodyCodec.TryReadPosition(body, out position);
            }

            offset += 4 + length;
        }

        position = default;
        return false;
    }

    private static ContentSnapshot BuildContent(
        MapId? classStartMap = null,
        bool includeMissingMap = false,
        bool includeInvalidRespawnWarps = false,
        bool warpByArea = false,
        MapDeathRule wildsDeath = default,
        bool appearing = false)
    {
        ContentSnapshot basic = OnlineServerHarness.BuildContent();
        MapContent source = basic.Maps.Get(TestData.Map);
        MapDefinition sourceDefinition = source.Definition with
        {
            Warps = warpByArea
                ? []
                : [new WarpEdge(WarpTile, new WarpTarget(SecondMapId, SecondSpawnTile, Direction.Right))],
            Areas = warpByArea
                ?
                [
                    new MapArea(
                        1,
                        MapAreaKind.Warp,
                        new WorldRect(WarpTile.X * WorldUnits.PerTile, WarpTile.Y * WorldUnits.PerTile, WorldUnits.PerTile, WorldUnits.PerTile),
                        warp: new WarpTarget(SecondMapId, SecondSpawnTile, Direction.Right)),
                ]
                : [],
        };

        ImmutableArray<WarpEdge> wildsWarps = [];
        if (includeInvalidRespawnWarps)
        {
            wildsWarps =
            [
                new WarpEdge(
                    SecondSpawnTile,
                    new WarpTarget(TestData.Map, DistantRespawnTile, Direction.Right)),
                new WarpEdge(
                    SecondSpawnTile,
                    new WarpTarget(VillageOtherMapId, VillageStart, Direction.Right)),
            ];
        }

        MapDefinition secondDefinition = source.Definition with
        {
            Id = SecondMapId,
            Zone = SecondZone,
            Warps = wildsWarps,
            Death = wildsDeath,
        };
        MapDefinition otherVillageDefinition = source.Definition with
        {
            Id = VillageOtherMapId,
            Zone = TestData.Zone,
            Warps = [],
        };

        var maps = new List<MapContent>
        {
            new(sourceDefinition, source.Chunks),
            new(secondDefinition, source.Chunks),
            new(otherVillageDefinition, source.Chunks),
        };

        if (includeMissingMap)
        {
            MapDefinition missingDefinition = source.Definition with
            {
                Id = MissingMapId,
                Zone = MissingZone,
                Warps = [],
            };
            maps.Add(new MapContent(missingDefinition, source.Chunks));
        }

        ClassDefinition classDefinition = basic.Definitions.Classes.All[0] with
        {
            StartMap = classStartMap ?? TestData.Map,
        };
        var definitions = new DefinitionSet(
            new DefinitionCatalog<ClassDefinition>([classDefinition]),
            basic.Definitions.Items,
            basic.Definitions.Npcs,
            basic.Definitions.Shops,
            basic.Definitions.Tilesets)
        {
            VisualEffects = new DefinitionCatalog<VisualEffectDefinition>(appearing
                ?
                [
                    new VisualEffectDefinition
                    {
                        Id = ContentId<VisualEffectDefinition>.New(),
                        Name = default,
                        Moment = VisualEffectMoment.Appear,
                    },
                ]
                : []),
        };

        return new ContentSnapshot(
            basic.Revision,
            basic.SchemaVersion,
            definitions,
            new MapCatalog([.. maps]),
            basic.Assets,
            basic.Rules,
            basic.Localization);
    }

    private sealed class RecordingLoggerFactory : ILoggerFactory
    {
        private readonly object _gate = new();

        public List<string> Messages { get; } = [];

        public ILogger CreateLogger(string categoryName) => new RecordingLogger(this);

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public void Dispose()
        {
        }

        private sealed class RecordingLogger(RecordingLoggerFactory owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (logLevel < LogLevel.Warning)
                {
                    return;
                }

                lock (owner._gate)
                {
                    owner.Messages.Add(formatter(state, exception));
                }
            }
        }
    }
}
