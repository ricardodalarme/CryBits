using CryBits.Client.Replication;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Contracts.Common;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Areas;
using CryBits.Gameplay.Server.Spells;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Messages;
using CryBits.Networking.Snapshots;
using CryBits.Rendering.Views;
using CryBits.Server.Replication;
using CryBits.Server.Sessions;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;
using System.Buffers;
using System.Buffers.Binary;

namespace CryBits.Server.Tests.Replication;

/// <summary>
/// Covers how persistent ground areas travel to clients and sit beside the snapshot stream.
/// </summary>
[Collection(ReplicationCollection.Name)]
public sealed class AreaReplicationTests
{
    /// <summary>A nearby area replicates as an Area entity and never breaks the player's snapshot stream.</summary>
    [Fact]
    public void A_nearby_area_replicates_and_does_not_stall_the_snapshot_stream()
    {
        var harness = new ReplicationHarness();
        EntityHandle area = AddArea(harness, 11, 10);
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);

        SnapshotBuildResult keyframe = harness.Tick();

        Assert.Equal(SnapshotBuildStatus.Keyframe, keyframe.Status);
        Assert.Equal(3, keyframe.SpawnCount);
        Assert.NotEqual(WireEntityId.None, harness.AliasOf(area));
        Assert.Contains(area, harness.Visible);
        SnapshotReadResult decoded = ReplicationHarness.Decode(keyframe);
        Assert.True(decoded.Success);
        EntitySpawnSnapshot areaSpawn = Assert.Single(decoded.Spawns, spawn => spawn.Kind == EntityKind.Area);
        Assert.Equal(harness.AliasOf(area), areaSpawn.Id);
        var areaComponents = ReplicationTestKit.EntryIds(areaSpawn.Components.Span);
        Assert.Contains(SnapshotComponentId.Position, areaComponents);
        Assert.Contains(RpgShared.Model.Components.NumberOf<AreaView>(), areaComponents);

        harness.AckAll();
        SnapshotBuildResult update = harness.Tick(zone => ReplicationTestKit.Move(zone, npc, 13, 10));

        Assert.Equal(SnapshotBuildStatus.Delta, update.Status);
        Assert.Equal(1, update.UpdateCount);
        SnapshotReadResult decodedUpdate = ReplicationHarness.Decode(update);
        Assert.True(decodedUpdate.Success);
        Assert.Equal(harness.AliasOf(npc), decodedUpdate.Updates[0].Id);
        Assert.Empty(decodedUpdate.Spawns);
    }

    /// <summary>An area created by a real spell cast is indexed, replicated and drawn from its public view.</summary>
    [Fact]
    public void An_area_created_by_a_spell_is_indexed_and_replicated()
    {
        var areaId = new ContentId<AreaDefinition>(Guid.Parse("a2200000-0000-4000-8000-000000000010"));
        var spellId = new ContentId<SpellDefinition>(Guid.Parse("a2200001-0000-4000-8000-000000000010"));
        var area = new AreaDefinition
        {
            Id = areaId,
            Name = new LocalizationKey("area.test.name"),
            Description = new LocalizationKey("area.test.description"),
            Shape = AreaShape.Circle,
            RadiusTiles = 1,
            WarningTicks = 10,
            Pulses = 5,
            PulseIntervalTicks = 10,
            StayEffects = [new DamageEffect(1)],
        };
        var spell = new SpellDefinition
        {
            Id = spellId,
            Name = new LocalizationKey("spell.test.name"),
            Key = "test_area",
            Target = SpellTarget.Self,
            RangeTiles = 0,
            Area = areaId,
        };
        ContentSnapshot template = ReplicationTestKit.NewContent();
        ContentSnapshot content = template.WithDefinitions(template.Definitions with
        {
            Areas = new DefinitionCatalog<AreaDefinition>([area]),
            Spells = new DefinitionCatalog<SpellDefinition>([spell]),
        });
        var harness = new ReplicationHarness(content: content);
        Spellbook book = Spellbook.Empty;
        Assert.True(book.TryLearn(spellId, out book));
        harness.Zone.World.Add(harness.LocalPlayer, book);
        harness.Zone.World.Add(harness.LocalPlayer, Casting.Empty);

        var boundary = new BuffersPhaseBoundary(harness.Zone.World);
        var tick = new Tick(harness.NextTick);
        harness.Zone.BeginTick(tick, content);
        boundary.Commands.Add(new PlayerCommand<CastSpell>(
            harness.LocalPlayer,
            1,
            new CastSpell(spellId, EntityHandle.None)));
        boundary.OnPhaseEntering(SystemPhase.Simulation);
        var context = new SystemContext(
            harness.Zone.World,
            content,
            new TickContext(tick, new TickRate(30), content.Revision, harness.Zone.WorldSeed),
            harness.Zone.Spatial,
            harness.Zone.Random,
            boundary.Commands,
            boundary.Events,
            boundary.Structural);
        new SpellSystem().Execute(context);
        new AreaSystem().Execute(context);
        boundary.OnPhaseCompleted(SystemPhase.Simulation, context);
        boundary.Commands.Clear();
        harness.Zone.EndTick();

        EntityHandle areaHandle = EntityHandle.None;
        foreach (var handle in harness.Zone.World.Query<AreaState>())
        {
            areaHandle = handle;
        }

        Assert.False(areaHandle.IsNone);
        Assert.True(harness.Zone.World.Has<Position>(areaHandle));
        Assert.True(harness.Zone.World.Has<AreaState>(areaHandle));
        Assert.True(harness.Zone.World.Has<AreaView>(areaHandle));
        Assert.False(harness.Zone.World.Has<PlayerProfile>(areaHandle));
        Assert.False(harness.Zone.World.Has<NpcState>(areaHandle));
        Assert.False(harness.Zone.World.Has<GroundItem>(areaHandle));
        Assert.False(harness.Zone.World.Has<Appearance>(areaHandle));
        harness.Zone.Spatial.Validate(harness.Zone.World);
        Assert.True(boundary.Structural.Rejections.IsEmpty);

        SnapshotBuildResult keyframe = harness.Tick();

        Assert.Equal(SnapshotBuildStatus.Keyframe, keyframe.Status);
        Assert.Equal(2, keyframe.SpawnCount);
        Assert.NotEqual(WireEntityId.None, harness.AliasOf(areaHandle));
        Assert.Contains(areaHandle, harness.Visible);
        SnapshotReadResult decoded = ReplicationHarness.Decode(keyframe);
        Assert.True(decoded.Success);
        EntitySpawnSnapshot spawn = Assert.Single(
            decoded.Spawns,
            candidate => candidate.Key == harness.Zone.World.Entities.Key(areaHandle));
        Assert.Equal(EntityKind.Area, spawn.Kind);
        var components = ReplicationTestKit.EntryIds(spawn.Components.Span);
        Assert.Contains(SnapshotComponentId.Position, components);
        Assert.Contains(RpgShared.Model.Components.NumberOf<AreaView>(), components);
    }

    /// <summary>Clearing the owner's last friendly area sends an empty list that clears the client.</summary>
    [Fact]
    public void A_cleared_friendly_area_list_reaches_the_owner()
    {
        var harness = new ReplicationHarness();
        EntityHandle area = AddArea(harness, 11, 10, harness.LocalPlayer);
        EntityKey areaKey = harness.Zone.World.Entities.Key(area);
        SetFriendlyAreas(harness.Zone, harness.LocalPlayer, areaKey);
        SnapshotBuildResult first = harness.Tick();
        var client = new ReplicaWorld();
        Apply(client, first);
        harness.Ack(first.SnapshotSequence);
        Assert.True(client.TryGet(harness.Zone.World.Entities.Key(harness.LocalPlayer), out ReplicaEntity? self));
        Assert.True(self!.FriendlyAreas.Contains(areaKey));

        SnapshotBuildResult cleared = harness.Tick(zone =>
            SetFriendlyAreas(zone, harness.LocalPlayer));
        Assert.Equal(SnapshotBuildStatus.Delta, cleared.Status);
        Apply(client, cleared);
        Assert.True(client.TryGet(harness.Zone.World.Entities.Key(harness.LocalPlayer), out self));
        Assert.True(self!.FriendlyAreas.IsEmpty);
    }

    /// <summary>A keyframe gives the owner its friendly area list, but never sends it to another player.</summary>
    [Fact]
    public void A_keyframe_gives_only_the_owner_its_friendly_areas()
    {
        var harness = new ReplicationHarness();
        EntityHandle area = AddArea(harness, 11, 10, harness.LocalPlayer);
        EntityKey areaKey = harness.Zone.World.Entities.Key(area);
        EntityHandle other = ReplicationTestKit.NewPlayer(harness.Zone, 10, 11, "Other");
        SetFriendlyAreas(harness.Zone, harness.LocalPlayer, areaKey);
        SetFriendlyAreas(harness.Zone, other, areaKey);

        SnapshotBuildResult built = harness.Tick();
        SnapshotReadResult decoded = ReplicationHarness.Decode(built);
        Assert.True(decoded.Success);

        EntitySpawnSnapshot own = decoded.Spawns.Single(
            spawn => spawn.Key == harness.Zone.World.Entities.Key(harness.LocalPlayer));
        EntitySpawnSnapshot theirs = decoded.Spawns.Single(
            spawn => spawn.Key == harness.Zone.World.Entities.Key(other));
        AreaFriends ownFriends = FriendlyAreasOf(own);
        Assert.True(ownFriends.Contains(areaKey));
        Assert.False(TryEntry(theirs.Components.Span, AreaFriendsComponent, out _));

        var client = new ReplicaWorld();
        Apply(client, built);
        Assert.True(client.TryGet(harness.Zone.World.Entities.Key(harness.LocalPlayer), out ReplicaEntity? self));
        Assert.True(self!.FriendlyAreas.Contains(areaKey));
        Assert.True(client.TryGet(areaKey, out _));
    }

    /// <summary>A late joiner receives its own friendly areas with the first keyframe.</summary>
    [Fact]
    public void A_late_join_keyframe_carries_the_players_friendly_areas()
    {
        var harness = new ReplicationHarness();
        EntityHandle area = AddArea(harness, 11, 10, harness.LocalPlayer);
        EntityKey areaKey = harness.Zone.World.Entities.Key(area);
        _ = harness.Tick();

        EntityHandle late = ReplicationTestKit.NewPlayer(harness.Zone, 10, 11, "Late");
        EntityKey lateKey = harness.Zone.World.Entities.Key(late);
        SetFriendlyAreas(harness.Zone, late, areaKey);

        var session = ReplicationTestKit.NewSession(2);
        var state = new ObserverState();
        state.EnterZone(harness.Zone.Id);
        ObserverInterest observer = harness.Interest.RegisterObserver(
            session,
            harness.Zone.Id,
            late,
            harness.Zone.World.Read<Position>(late),
            InterestManager.DefaultAliasCapacity);
        _ = harness.Interest.SyncFrom(session, state, harness.Zone.World.Read<Position>(late));
        var visible = new List<EntityHandle>();
        _ = harness.Interest.Query(session, visible);
        var builder = new SnapshotBuilder(harness.Zone, ReplicationTestKit.Projection());

        SnapshotBuildResult built = builder.Build(observer);
        Assert.Equal(SnapshotBuildStatus.Keyframe, built.Status);
        SnapshotReadResult decoded = ReplicationHarness.Decode(built);
        Assert.True(decoded.Success);
        EntitySpawnSnapshot spawn = decoded.Spawns.Single(candidate => candidate.Key == lateKey);
        Assert.True(FriendlyAreasOf(spawn).Contains(areaKey));
        Assert.Contains(decoded.Spawns, candidate => candidate.Key == areaKey);
    }

    /// <summary>A reconnect keyframe restores the owner's friendly areas after the replica is reset.</summary>
    [Fact]
    public void A_reconnect_keyframe_restores_the_owners_friendly_areas()
    {
        var harness = new ReplicationHarness();
        EntityHandle area = AddArea(harness, 11, 10, harness.LocalPlayer);
        EntityKey areaKey = harness.Zone.World.Entities.Key(area);
        SetFriendlyAreas(harness.Zone, harness.LocalPlayer, areaKey);
        SnapshotBuildResult first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        var client = new ReplicaWorld();
        Apply(client, first);
        Assert.True(client.TryGet(harness.Zone.World.Entities.Key(harness.LocalPlayer), out ReplicaEntity? self));
        Assert.True(self!.FriendlyAreas.Contains(areaKey));

        client.Reset();
        var writer = new ArrayBufferWriter<byte>();
        Assert.True(MessageRegistry.TryWrite(
            MessageIds.KeyframeRequest,
            new KeyframeRequest(ReplicationTestKit.ZoneId.Value, 0),
            writer));
        KeyframeResponseResult response = harness.Builder.BuildKeyframeResponse(
            harness.Observer,
            writer.WrittenSpan);
        Assert.True(response.Success, response.Detail);
        KeyframeResponseReadResult read = KeyframeCodec.ReadResponse(
            new ReadOnlySequence<byte>(response.Payload));
        Assert.True(read.Success);
        SnapshotReadResult decoded = SnapshotCodec.Read(
            new ReadOnlySequence<byte>(read.Response.Payload));
        Assert.True(decoded.Success);
        Assert.True(client.Apply(new ReplicaSnapshotMapper().Map(in decoded)).Applied);

        Assert.True(client.TryGet(harness.Zone.World.Entities.Key(harness.LocalPlayer), out self));
        Assert.True(self!.FriendlyAreas.Contains(areaKey));
        Assert.True(client.TryGet(areaKey, out _));
    }

    /// <summary>A lost snapshot still leaves the friendly area in the next delta.</summary>
    [Fact]
    public void A_lost_snapshot_does_not_drop_the_owners_friendly_area_from_the_next_delta()
    {
        var harness = new ReplicationHarness();
        SnapshotBuildResult initial = harness.Tick();
        var client = new ReplicaWorld();
        Apply(client, initial);
        harness.Ack(initial.SnapshotSequence);

        EntityHandle area = default;
        EntityKey areaKey = default;
        SnapshotBuildResult lost = harness.Tick(zone =>
        {
            area = AddArea(zone, 11, 10, harness.LocalPlayer);
            areaKey = zone.World.Entities.Key(area);
            SetFriendlyAreas(zone, harness.LocalPlayer, areaKey);
        });
        Assert.Equal(SnapshotBuildStatus.Delta, lost.Status);
        Assert.True(lost.SpawnCount >= 1);

        // The client never applied or acknowledged the lost delta.
        SnapshotBuildResult next = harness.Tick();
        Assert.Equal(SnapshotBuildStatus.Delta, next.Status);
        Apply(client, next);
        Assert.True(client.TryGet(harness.Zone.World.Entities.Key(harness.LocalPlayer), out ReplicaEntity? self));
        Assert.True(self!.FriendlyAreas.Contains(areaKey));
        Assert.True(client.TryGet(areaKey, out _));
    }

    /// <summary>An area created between snapshots reaches the owner with the next snapshot.</summary>
    [Fact]
    public void An_area_created_on_a_non_snapshot_tick_reaches_the_owner_on_the_next_snapshot()
    {
        var harness = new ReplicationHarness();
        SnapshotBuildResult initial = harness.Tick();
        var client = new ReplicaWorld();
        Apply(client, initial);
        harness.Ack(initial.SnapshotSequence);

        EntityKey areaKey;
        harness.Zone.BeginTick(new Tick(harness.NextTick), harness.Content);
        EntityHandle area = AddArea(harness.Zone, 11, 10, harness.LocalPlayer);
        areaKey = harness.Zone.World.Entities.Key(area);
        SetFriendlyAreas(harness.Zone, harness.LocalPlayer, areaKey);
        harness.Zone.EndTick();

        SnapshotBuildResult next = harness.Tick();
        Assert.Equal(SnapshotBuildStatus.Delta, next.Status);
        Assert.True(next.SpawnCount >= 1);
        Apply(client, next);
        Assert.True(client.TryGet(harness.Zone.World.Entities.Key(harness.LocalPlayer), out ReplicaEntity? self));
        Assert.True(self!.FriendlyAreas.Contains(areaKey));
        Assert.True(client.TryGet(areaKey, out _));
    }

    private static ushort AreaFriendsComponent => RpgShared.Model.Components.NumberOf<AreaFriends>();

    private static EntityHandle AddArea(ReplicationHarness harness, int x, int y, EntityHandle source = default) =>
        AddArea(harness.Zone, x, y, source);

    private static EntityHandle AddArea(ZoneState zone, int x, int y, EntityHandle source = default)
    {
        var definition = new ContentId<AreaDefinition>(Guid.Parse("a2200000-0000-4000-8000-000000000001"));
        var handle = zone.World.Create(EntityKey.New());
        zone.World.Add(handle, ReplicationTestKit.Place(x, y));
        zone.World.Add(
            handle,
            new AreaState(
                definition,
                source,
                AreaShape.Circle,
                1,
                1,
                1,
                1,
                WarningUntilTick: 0,
                NextPulseTick: 0,
                PulsesLeft: 1,
                CreatedTick: 0));
        zone.World.Add(
            handle,
            new AreaView(
                definition,
                AreaShape.Circle,
                1,
                1,
                1,
                1,
                StartTick: 0,
                WarningUntilTick: 0,
                NextPulseTick: 0,
                PulseIntervalTicks: 10,
                PulsesLeft: 1,
                AreaTargets.Enemies));
        ReplicationTestKit.Index(zone, handle);
        return handle;
    }

    private static void SetFriendlyAreas(ZoneState zone, EntityHandle player, params EntityKey[] areas)
    {
        var has = zone.World.Has<AreaFriends>(player);
        var current = has ? zone.World.Read<AreaFriends>(player) : AreaFriends.Empty;
        if (areas.Length == 0)
        {
            AreaFriends empty = current.WithoutAll();
            if (has && !current.Equals(empty))
            {
                using var write = zone.World.Write<AreaFriends>(player);
                write.Value = empty;
            }

            return;
        }

        AreaFriends next = AreaFriends.Empty;
        foreach (EntityKey area in areas)
        {
            next = next.With(area);
        }

        if (has)
        {
            if (!current.Equals(next))
            {
                using var write = zone.World.Write<AreaFriends>(player);
                write.Value = next;
            }
        }
        else
        {
            _ = zone.World.Add(player, next);
        }
    }

    private static void Apply(ReplicaWorld client, SnapshotBuildResult built)
    {
        SnapshotReadResult decoded = ReplicationHarness.Decode(built);
        Assert.True(decoded.Success);
        Assert.True(client.Apply(new ReplicaSnapshotMapper().Map(in decoded)).Applied);
    }

    private static AreaFriends FriendlyAreasOf(EntitySpawnSnapshot spawn)
    {
        Assert.True(
            TryEntry(spawn.Components.Span, AreaFriendsComponent, out byte[] body),
            "The player spawn has no AreaFriends component.");
        Assert.True(WireSets.TryRead(body, out AreaFriends friends));
        return friends;
    }

    private static bool TryEntry(ReadOnlySpan<byte> set, ushort id, out byte[] body)
    {
        var offset = 0;
        while (set.Length - offset >= 4)
        {
            ushort number = BinaryPrimitives.ReadUInt16LittleEndian(set[offset..]);
            ushort length = BinaryPrimitives.ReadUInt16LittleEndian(set[(offset + 2)..]);
            offset += 4;
            if (length > set.Length - offset)
            {
                break;
            }

            if (number == id)
            {
                body = set.Slice(offset, length).ToArray();
                return true;
            }

            offset += length;
        }

        body = [];
        return false;
    }
}
