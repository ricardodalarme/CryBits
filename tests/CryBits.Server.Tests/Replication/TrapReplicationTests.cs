using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Areas;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Snapshots;
using CryBits.Server.Replication;
using CryBits.Server.Sessions;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Zones;

namespace CryBits.Server.Tests.Replication;

/// <summary>Covers what each client learns about a trap: owner, party, detected enemy and hidden enemy.</summary>
[Collection(ReplicationCollection.Name)]
public sealed class TrapReplicationTests
{
    private static readonly ContentId<AreaDefinition> TrapId =
        new(Guid.Parse("a2202000-0000-4000-8000-000000000003"));

    private static readonly ContentId<StatusDefinition> DetectId =
        new(Guid.Parse("a2204000-0000-4000-8000-000000000011"));

    private static readonly ContentId<StatusDefinition> InvisibleId =
        new(Guid.Parse("a2204000-0000-4000-8000-000000000012"));

    /// <summary>A hidden trap is spawned for its owner and party but never sent to an undetecting enemy.</summary>
    [Fact]
    public void Hidden_trap_reaches_owner_and_party_but_not_enemy()
    {
        var harness = new ReplicationHarness(content: TrapContent());
        EntityHandle trap = AddTrap(harness, 11, 10, harness.LocalPlayer);
        EntityKey trapKey = harness.Zone.World.Entities.Key(trap);
        EntityKey ownerKey = harness.Zone.World.Entities.Key(harness.LocalPlayer);
        SetFriendlyAreas(harness, harness.LocalPlayer, trapKey);

        EntityHandle enemy = ReplicationTestKit.NewPlayer(harness.Zone, 10, 11, "Enemy");
        EntityHandle ally = ReplicationTestKit.NewPlayer(harness.Zone, 10, 11, "Ally");
        SnapshotBuildResult ownerBuild = harness.Tick();
        SnapshotReadResult ownerRead = ReplicationHarness.Decode(ownerBuild);
        Assert.True(ownerRead.Success);
        Assert.Contains(ownerRead.Spawns, spawn => spawn.Key == trapKey);
        Assert.True(FriendlyAreasOf(ownerRead, ownerKey).Contains(trapKey));

        var enemyObserver = Observe(harness, enemy, seed: 2, out SessionId enemySession, out _);
        var visible = new List<EntityHandle>();
        _ = harness.Interest.Query(enemySession, visible);
        Assert.DoesNotContain(trap, visible);
        SnapshotReadResult enemyRead = ReadKeyframe(harness, enemyObserver);
        Assert.DoesNotContain(enemyRead.Spawns, spawn => spawn.Key == trapKey);

        var allyObserver = Observe(harness, ally, seed: 3, out SessionId allySession, out _);
        harness.Interest.SetParty(allySession, [ownerKey]);
        _ = harness.Interest.Query(allySession, visible);
        Assert.Contains(trap, visible);
        SnapshotReadResult allyRead = ReadKeyframe(harness, allyObserver);
        Assert.Contains(allyRead.Spawns, spawn => spawn.Key == trapKey);

        // A party member also sees the owner's trap as friendly.
        Assert.False(TrapSight.Hidden(
            harness.Content,
            harness.Zone.World,
            ally,
            [ownerKey],
            trap));
    }

    /// <summary>A detection status reveals the trap to an enemy, in interest and in its keyframe.</summary>
    [Fact]
    public void Detection_status_reveals_the_trap_to_an_enemy_on_the_wire()
    {
        var harness = new ReplicationHarness(content: TrapContent());
        EntityHandle trap = AddTrap(harness, 11, 10, harness.LocalPlayer);
        EntityKey trapKey = harness.Zone.World.Entities.Key(trap);
        EntityHandle enemy = ReplicationTestKit.NewPlayer(harness.Zone, 10, 11, "Enemy");
        _ = harness.Tick();

        var enemyObserver = Observe(harness, enemy, seed: 2, out SessionId enemySession, out _);
        var visible = new List<EntityHandle>();
        _ = harness.Interest.Query(enemySession, visible);
        Assert.DoesNotContain(trap, visible);

        AddStatus(harness.Zone.World, enemy, DetectId);
        _ = harness.Interest.Query(enemySession, visible);
        Assert.Contains(trap, visible);
        SnapshotReadResult read = ReadKeyframe(harness, enemyObserver);
        Assert.Contains(read.Spawns, spawn => spawn.Key == trapKey);
    }

    /// <summary>Losing detection by status or radius removes the trap from interest and the next keyframe.</summary>
    [Fact]
    public void Losing_detection_removes_the_trap_from_interest_and_keyframe()
    {
        var harness = new ReplicationHarness(content: TrapContent());
        EntityHandle trap = AddTrap(harness, 11, 10, harness.LocalPlayer);
        EntityKey trapKey = harness.Zone.World.Entities.Key(trap);
        EntityHandle enemy = ReplicationTestKit.NewPlayer(harness.Zone, 10, 11, "Enemy");
        _ = harness.Tick();

        var enemyObserver = Observe(harness, enemy, seed: 2, out SessionId enemySession, out _);
        var visible = new List<EntityHandle>();
        AddStatus(harness.Zone.World, enemy, DetectId);
        _ = harness.Interest.Query(enemySession, visible);
        Assert.Contains(trap, visible);
        Assert.Contains(ReadKeyframe(harness, enemyObserver).Spawns, spawn => spawn.Key == trapKey);

        ClearStatuses(harness.Zone.World, enemy);
        _ = harness.Interest.Query(enemySession, visible);
        Assert.DoesNotContain(trap, visible);
        Assert.Contains(trap, enemyObserver.Left.ToArray());
        Assert.DoesNotContain(ReadKeyframe(harness, enemyObserver).Spawns, spawn => spawn.Key == trapKey);

        AddStatus(harness.Zone.World, enemy, DetectId);
        _ = harness.Interest.Query(enemySession, visible);
        Assert.Contains(trap, visible);
        ReplicationTestKit.Move(harness.Zone, enemy, 40, 10);
        harness.Interest.SetPosition(enemySession, harness.Zone.World.Read<Position>(enemy));
        _ = harness.Interest.Query(enemySession, visible);
        Assert.DoesNotContain(trap, visible);
        Assert.Contains(trap, enemyObserver.Left.ToArray());
        Assert.DoesNotContain(ReadKeyframe(harness, enemyObserver).Spawns, spawn => spawn.Key == trapKey);
    }

    /// <summary>When the owner becomes invisible, the party loses the trap and its friendly key.</summary>
    [Fact]
    public void Party_loses_a_trap_when_its_owner_hides()
    {
        var harness = new ReplicationHarness(content: TrapContent());
        EntityHandle trap = AddTrap(harness, 11, 10, harness.LocalPlayer);
        EntityKey trapKey = harness.Zone.World.Entities.Key(trap);
        EntityKey ownerKey = harness.Zone.World.Entities.Key(harness.LocalPlayer);
        SetFriendlyAreas(harness, harness.LocalPlayer, trapKey);
        EntityHandle ally = ReplicationTestKit.NewPlayer(harness.Zone, 10, 11, "Ally");
        SetFriendlyAreas(harness, ally, trapKey);
        _ = harness.Tick();

        var allyObserver = Observe(harness, ally, seed: 3, out SessionId allySession, out _);
        harness.Interest.SetParty(allySession, [ownerKey]);
        var visible = new List<EntityHandle>();
        _ = harness.Interest.Query(allySession, visible);
        Assert.Contains(trap, visible);
        SnapshotReadResult before = ReadKeyframe(harness, allyObserver);
        Assert.Contains(before.Spawns, spawn => spawn.Key == trapKey);

        AddStatus(harness.Zone.World, harness.LocalPlayer, InvisibleId);
        _ = harness.Interest.Query(allySession, visible);
        Assert.DoesNotContain(trap, visible);
        SnapshotReadResult after = ReadKeyframe(harness, allyObserver);
        Assert.DoesNotContain(after.Spawns, spawn => spawn.Key == trapKey);
    }

    private static ContentSnapshot TrapContent()
    {
        var content = ReplicationTestKit.NewContent();
        var trap = new AreaDefinition
        {
            Id = TrapId,
            Name = new LocalizationKey("area.trap.test"),
            Description = new LocalizationKey("area.trap.test.description"),
            IsTrap = true,
            Shape = AreaShape.Circle,
            RadiusTiles = 1,
            WarningTicks = 0,
            Pulses = 1,
            PulseIntervalTicks = 10,
            Targets = AreaTargets.Enemies,
            MaxPerOwner = 2,
            DetectionStatusKey = "detect_traps",
            PerceptionStatKey = "will",
            PerceptionDifficulty = 10,
            DetectionRadiusTiles = 8,
            EnterEffects = [new DamageEffect(10)],
        };
        var detect = new StatusDefinition
        {
            Id = DetectId,
            Name = new LocalizationKey("status.detect_traps"),
            Key = "detect_traps",
            Polarity = StatusPolarity.Positive,
        };
        var invisible = new StatusDefinition
        {
            Id = InvisibleId,
            Name = new LocalizationKey("status.invisible"),
            Key = "invisible_test",
            Polarity = StatusPolarity.Positive,
            Restrictions = StatusRestriction.Invisible,
        };
        return content.WithDefinitions(content.Definitions with
        {
            Areas = new DefinitionCatalog<AreaDefinition>([trap]),
            Statuses = new DefinitionCatalog<StatusDefinition>([detect, invisible]),
        });
    }

    private static EntityHandle AddTrap(ReplicationHarness harness, int x, int y, EntityHandle source)
    {
        EntityHandle handle = harness.Zone.World.Create(EntityKey.New());
        harness.Zone.World.Add(handle, ReplicationTestKit.Place(x, y));
        harness.Zone.World.Add(
            handle,
            new AreaState(
                TrapId,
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
        harness.Zone.World.Add(
            handle,
            new AreaView(
                TrapId,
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
        ReplicationTestKit.Index(harness.Zone, handle);
        return handle;
    }

    private static void SetFriendlyAreas(ReplicationHarness harness, EntityHandle player, EntityKey trap)
    {
        using var write = harness.Zone.World.Write<AreaFriends>(player);
        write.Value = write.Value.With(trap);
    }

    private static ObserverInterest Observe(
        ReplicationHarness harness,
        EntityHandle player,
        byte seed,
        out SessionId session,
        out ObserverState state)
    {
        session = ReplicationTestKit.NewSession(seed);
        state = new ObserverState();
        state.EnterZone(harness.Zone.Id);
        ObserverInterest observer = harness.Interest.RegisterObserver(
            session,
            harness.Zone.Id,
            player,
            harness.Zone.World.Read<Position>(player),
            InterestManager.DefaultAliasCapacity);
        _ = harness.Interest.SyncFrom(session, state, harness.Zone.World.Read<Position>(player));
        var visible = new List<EntityHandle>();
        _ = harness.Interest.Query(session, visible);
        return observer;
    }

    private static SnapshotReadResult ReadKeyframe(ReplicationHarness harness, ObserverInterest observer)
    {
        var builder = new SnapshotBuilder(harness.Zone, ReplicationTestKit.Projection());
        SnapshotBuildResult result = builder.Build(observer);
        Assert.Equal(SnapshotBuildStatus.Keyframe, result.Status);
        SnapshotReadResult read = ReplicationHarness.Decode(result);
        Assert.True(read.Success);
        return read;
    }

    private static AreaFriends FriendlyAreasOf(SnapshotReadResult read, EntityKey key)
    {
        EntitySpawnSnapshot spawn = Assert.Single(read.Spawns, candidate => candidate.Key == key);
        ushort wanted = CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<AreaFriends>();
        ReadOnlySpan<byte> set = spawn.Components.Span;
        var offset = 0;
        while (set.Length - offset >= 4)
        {
            ushort id = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(set[offset..]);
            ushort length = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(set[(offset + 2)..]);
            offset += 4;
            if (length > set.Length - offset)
            {
                break;
            }

            if (id == wanted)
            {
                Assert.True(WireSets.TryRead(set.Slice(offset, length), out AreaFriends friends));
                return friends;
            }

            offset += length;
        }

        Assert.Fail("The player spawn has no AreaFriends component.");
        return default;
    }

    private static void ClearStatuses(World world, EntityHandle entity)
    {
        if (world.Has<ActiveStatuses>(entity))
        {
            using var write = world.Write<ActiveStatuses>(entity);
            write.Value = ActiveStatuses.Empty;
        }
    }

    private static void AddStatus(World world, EntityHandle entity, ContentId<StatusDefinition> status)
    {
        var statuses = world.Has<ActiveStatuses>(entity) ? world.Read<ActiveStatuses>(entity) : ActiveStatuses.Empty;
        statuses = statuses.WithSlot(0, new StatusInstance(status, default, 0, 0, 0, 1));
        if (world.Has<ActiveStatuses>(entity))
        {
            using var write = world.Write<ActiveStatuses>(entity);
            write.Value = statuses;
        }
        else
        {
            world.Add(entity, statuses);
        }
    }

}
