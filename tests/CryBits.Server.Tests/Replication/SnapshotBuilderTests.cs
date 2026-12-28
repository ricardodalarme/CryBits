using CryBits.Content.Definitions;
using CryBits.Contracts.Common;
using CryBits.Contracts.Components;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Registration;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Networking.Snapshots;
using CryBits.Server.Replication;
using CryBits.Simulation.Modules;
using System.Buffers.Binary;

namespace CryBits.Server.Tests.Replication;

/// <summary>
/// Covers the per-observer snapshot builder: spawns, updates, despawns, keyframes, determinism, and the
/// invariant that encoding never mutates the observer's interest state.
/// </summary>
[Collection(ReplicationCollection.Name)]
public sealed class SnapshotBuilderTests
{
    [Fact]
    public void FirstSnapshot_IsAKeyframeWithEveryVisibleEntity()
    {
        var harness = new ReplicationHarness();
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        EntityHandle groundItem = ReplicationTestKit.NewGroundItem(harness.Zone, 12, 10);

        SnapshotBuildResult result = harness.Tick();

        Assert.Equal(SnapshotBuildStatus.Keyframe, result.Status);
        Assert.True(result.IsKeyframe);
        Assert.Equal(1u, result.SnapshotSequence);
        Assert.Equal(0u, result.BaselineSequence);
        Assert.Equal(3, result.SpawnCount);
        Assert.Equal(0, result.UpdateCount);
        Assert.Equal(0, result.DespawnCount);

        SnapshotReadResult decoded = ReplicationHarness.Decode(result);
        Assert.True(decoded.Success);
        Assert.True((decoded.Header.Flags & SnapshotFlags.Keyframe) != 0);
        Assert.Equal(ReplicationTestKit.ZoneId, decoded.Header.Zone);
        Assert.Equal(3, decoded.Spawns.Count);
        Assert.Empty(decoded.Updates);
        Assert.Empty(decoded.Despawns);

        Assert.Equal(EntityKind.Player, decoded.Spawns[0].Kind);
        Assert.Equal(EntityKind.Npc, decoded.Spawns[1].Kind);
        Assert.Equal(EntityKind.GroundItem, decoded.Spawns[2].Kind);
        Assert.Equal(new[] { 1u, 2u, 3u }, decoded.Spawns.Select(spawn => spawn.Id.Value).ToArray());

        Assert.Equal(npc, harness.Visible[1]);
        Assert.Equal(groundItem, harness.Visible[2]);
    }

    [Fact]
    public void PlayerSpawn_CarriesThePrivateSheetForTheOwnerOnly()
    {
        var harness = new ReplicationHarness();
        SnapshotBuildResult result = harness.Tick();

        EntitySpawnSnapshot spawn = ReplicationHarness.Decode(result).Spawns[0];
        ushort[] ids = ReplicationTestKit.EntryIds(spawn.Components.Span);

        Assert.Contains(SnapshotComponentId.Position, ids);
        Assert.Contains(SnapshotComponentId.Movement, ids);
        Assert.Contains(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Vitals.VitalPools>(), ids);
        Assert.Contains(SnapshotComponentId.Appearance, ids);
        Assert.Contains(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Characters.PlayerProfile>(), ids);
        Assert.Contains(SnapshotComponentId.Inventory, ids);
        Assert.Contains(SnapshotComponentId.Equipment, ids);
        Assert.Contains(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Hotbar.HotbarState>(), ids);
        Assert.Contains(SnapshotComponentId.Progression, ids);
        Assert.DoesNotContain(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<AreaFriends>(), ids);
        Assert.DoesNotContain(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Combat.AttackState>(), ids);
        Assert.DoesNotContain(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Ai.Aggro>(), ids);
        Assert.DoesNotContain(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Ai.PathFollow>(), ids);
        Assert.DoesNotContain(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Spawning.Spawn>(), ids);
        Assert.DoesNotContain(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Maps.ZoneTransfer>(), ids);

        Assert.Equal(ids.Order(), ids);
    }

    [Fact]
    public void AnotherPlayersWornEquipmentIsReplicatedButTheirPrivateSheetIsNot()
    {
        var harness = new ReplicationHarness();
        EntityHandle other = ReplicationTestKit.NewPlayer(harness.Zone, 10, 11, "Other");

        SnapshotBuildResult result = harness.Tick();

        EntitySpawnSnapshot spawn = ReplicationHarness.Decode(result).Spawns
            .Single(record => record.Key == harness.Zone.World.Entities.Key(other));

        ushort[] ids = ReplicationTestKit.EntryIds(spawn.Components.Span);
        Assert.Contains(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Characters.PlayerProfile>(), ids);
        Assert.Contains(SnapshotComponentId.Equipment, ids);
        Assert.DoesNotContain(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<AreaFriends>(), ids);
        Assert.DoesNotContain(SnapshotComponentId.Inventory, ids);
        Assert.DoesNotContain(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Hotbar.HotbarState>(), ids);
        Assert.DoesNotContain(SnapshotComponentId.Progression, ids);
    }

    [Fact]
    public void QuestLog_is_replicated_only_to_its_owner()
    {
        var harness = new ReplicationHarness();
        EntityHandle other = ReplicationTestKit.NewPlayer(harness.Zone, 10, 11, "Other");
        var quest = new ContentId<QuestDefinition>(Guid.Parse("66666666-6666-6666-6666-666666666666"));
        QuestLog log = default(QuestLog).With(0, new QuestEntry(quest, 2, 0, 0, 0, Done: false));
        harness.Zone.World.Add(harness.LocalPlayer, log);
        harness.Zone.World.Add(other, log);

        SnapshotReadResult decoded = ReplicationHarness.Decode(harness.Tick());

        EntitySpawnSnapshot own = decoded.Spawns.Single(
            spawn => spawn.Key == harness.Zone.World.Entities.Key(harness.LocalPlayer));
        EntitySpawnSnapshot theirs = decoded.Spawns.Single(
            spawn => spawn.Key == harness.Zone.World.Entities.Key(other));

        Assert.Contains(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Quests.QuestLog>(), ReplicationTestKit.EntryIds(own.Components.Span));
        Assert.DoesNotContain(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Quests.QuestLog>(), ReplicationTestKit.EntryIds(theirs.Components.Span));
        Assert.True(CryBits.Contracts.Modules.ComponentBytes.TryRead(
            FindEntry(own.Components.Span, CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Quests.QuestLog>()),
            out QuestLog decodedLog));
        Assert.Equal(log, decodedLog);
    }

    [Fact]
    public void NpcAndGroundItemGetTheirAppearanceSynthesizedFromContent()
    {
        var harness = new ReplicationHarness();
        ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        ReplicationTestKit.NewGroundItem(harness.Zone, 12, 10);

        SnapshotReadResult decoded = ReplicationHarness.Decode(harness.Tick());

        EntitySpawnSnapshot npc = decoded.Spawns.Single(record => record.Kind == EntityKind.Npc);
        EntitySpawnSnapshot item = decoded.Spawns.Single(record => record.Kind == EntityKind.GroundItem);

        Assert.True(WireSets.TryRead(
            FindEntry(npc.Components.Span, SnapshotComponentId.Appearance),
            out Appearance npcAppearance));
        Assert.Equal(ReplicationTestKit.NpcSprite, npcAppearance.Sprite);

        Assert.True(WireSets.TryRead(
            FindEntry(item.Components.Span, SnapshotComponentId.Appearance),
            out Appearance itemAppearance));
        Assert.Equal(ReplicationTestKit.ItemIcon, itemAppearance.Sprite);
    }

    [Fact]
    public void AppearanceIsOmittedWhenTheContentDoesNotResolve()
    {
        var harness = new ReplicationHarness(content: ReplicationTestKit.NewContent());
        EntityHandle npc = ReplicationTestKit.NewNpc(
            harness.Zone,
            11,
            10,
            new CryBits.Core.Ids.ContentId<CryBits.Content.Definitions.NpcDefinition>(Guid.Parse("abababab-abab-abab-abab-abababababab")));

        SnapshotReadResult decoded = ReplicationHarness.Decode(harness.Tick());

        EntitySpawnSnapshot spawn = decoded.Spawns.Single(record => record.Key == harness.Zone.World.Entities.Key(npc));
        Assert.Equal(EntityKind.Npc, spawn.Kind);
        Assert.DoesNotContain(SnapshotComponentId.Appearance, ReplicationTestKit.EntryIds(spawn.Components.Span));
        Assert.True(decoded.Success);
    }

    [Fact]
    public void Appearance_and_equipment_changes_replicate_once_to_other_observers()
    {
        var harness = new ReplicationHarness();
        EntityHandle other = ReplicationTestKit.NewPlayer(harness.Zone, 10, 11, "Other");
        SnapshotBuildResult first = harness.Tick();
        harness.Ack(first.SnapshotSequence);
        WireEntityId alias = harness.AliasOf(other);
        var look = new CryBits.Core.Ids.ContentId<CryBits.Content.Definitions.LookDefinition>(
            Guid.Parse("c1000000-0000-4000-8000-000000000002"));

        SnapshotBuildResult changed = harness.Tick(zone =>
        {
            using (var write = zone.World.Write<Appearance>(other))
            {
                write.Value = write.Value with { Look = look };
            }

            using (var write = zone.World.Write<EquipmentState>(other))
            {
                write.Value = write.Value.With(
                    EquipmentSlot.Weapon,
                    new ItemStack(ReplicationTestKit.ItemId, 1));
            }
        });

        EntityUpdateSnapshot update = ReplicationHarness.Decode(changed).Updates
            .Single(record => record.Id == alias);
        ushort[] ids = ReplicationTestKit.EntryIds(update.Components.Span);
        Assert.Contains(SnapshotComponentId.Appearance, ids);
        Assert.Contains(SnapshotComponentId.Equipment, ids);
        Assert.True(WireSets.TryRead(
            FindEntry(update.Components.Span, SnapshotComponentId.Appearance),
            out Appearance appearance));
        Assert.Equal(look, appearance.Look);

        harness.Ack(changed.SnapshotSequence);
        SnapshotBuildResult quiet = harness.Tick();

        Assert.Equal(0, quiet.UpdateCount);
    }

    [Fact]
    public void ACKedBaselineProducesAnEmptyDelta()
    {
        var harness = new ReplicationHarness();
        SnapshotBuildResult first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        SnapshotBuildResult second = harness.Tick();

        Assert.Equal(SnapshotBuildStatus.Delta, second.Status);
        Assert.Equal(2u, second.SnapshotSequence);
        Assert.Equal(1u, second.BaselineSequence);
        Assert.Equal(0, second.SpawnCount);
        Assert.Equal(0, second.UpdateCount);
        Assert.Equal(0, second.DespawnCount);

        SnapshotReadResult decoded = ReplicationHarness.Decode(second);
        Assert.True(decoded.Success);
        Assert.Empty(decoded.Spawns);
        Assert.Empty(decoded.Updates);
        Assert.Empty(decoded.Despawns);
    }

    [Fact]
    public void ChangedEntityProducesAnUpdateWithOnlyTheChangedComponent()
    {
        var harness = new ReplicationHarness();
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        SnapshotBuildResult first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        SnapshotBuildResult second = harness.Tick(zone => ReplicationTestKit.Move(zone, npc, 12, 10));

        Assert.Equal(SnapshotBuildStatus.Delta, second.Status);
        Assert.Equal(0, second.SpawnCount);
        Assert.Equal(1, second.UpdateCount);
        Assert.Equal(0, second.DespawnCount);

        EntityUpdateSnapshot update = ReplicationHarness.Decode(second).Updates.Single();
        Assert.Equal(harness.AliasOf(npc), update.Id);
        Assert.Equal(
            new[] { SnapshotComponentId.Position },
            ReplicationTestKit.EntryIds(update.Components.Span));

        Assert.True(WireSets.TryRead(update.Components.Span[4..], out Position position));
        Assert.Equal(new TilePosition(12, 10), position.Tile);
    }

    [Fact]
    public void WireComponentNumbersMatchTheSimulationNumbers()
    {
        // The server projects the changed simulation components straight onto wire ids.
        foreach (var wire in typeof(SnapshotComponentId).GetFields().Where(static field => field.Name != "Highest"))
        {
            if (typeof(ComponentId).GetField(wire.Name) is { } simulation)
            {
                Assert.Equal((wire.Name, simulation.GetRawConstantValue()), (wire.Name, wire.GetRawConstantValue()));
            }
        }
    }

    [Fact]
    public void AChangedSpellbookOrCastIsSentUnderItsOwnWireId()
    {
        var harness = new ReplicationHarness();
        EntityHandle player = harness.LocalPlayer;
        harness.Zone.World.Add(player, Spellbook.Empty);
        harness.Zone.World.Add(player, Casting.Empty);
        harness.Ack(harness.Tick().SnapshotSequence);
        var spell = new ContentId<SpellDefinition>(Guid.Parse("e2201000-0000-4000-8000-000000000001"));

        SnapshotBuildResult second = harness.Tick(zone =>
        {
            Assert.True(Spellbook.Empty.TryLearn(spell, out Spellbook book));
            using var write = zone.World.Write<Spellbook>(player);
            write.Value = book;
        });
        harness.Ack(second.SnapshotSequence);
        SnapshotBuildResult third = harness.Tick(zone =>
        {
            using var write = zone.World.Write<Casting>(player);
            write.Value = Casting.Empty.WithProjectile(
                0,
                new Projectile(spell.Value, EntityHandle.None, 0, 0, 1, 0, 1, 1, 0, EntityHandle.None, default));
        });

        Assert.Equal(
            new[] { CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Spells.Spellbook>() },
            ReplicationTestKit.EntryIds(ReplicationHarness.Decode(second).Updates.Single().Components.Span));
        Assert.Equal(
            new[] { CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Spells.Casting>() },
            ReplicationTestKit.EntryIds(ReplicationHarness.Decode(third).Updates.Single().Components.Span));
    }

    [Fact]
    public void CoalescedChangesSinceTheAckedBaselineAreReplayed()
    {
        var harness = new ReplicationHarness();
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        SnapshotBuildResult first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        // Two ticks pass without an acknowledgement: the client never adopted either snapshot, so the
        // next delta must still carry both changes.
        _ = harness.Tick(zone => ReplicationTestKit.Move(zone, npc, 12, 10));
        _ = harness.Tick(zone => ReplicationTestKit.SetVitals(zone, npc, 5));

        SnapshotBuildResult fourth = harness.Tick(zone => ReplicationTestKit.Move(zone, npc, 13, 10));

        Assert.Equal(SnapshotBuildStatus.Delta, fourth.Status);
        Assert.Equal(1u, fourth.BaselineSequence);

        EntityUpdateSnapshot update = ReplicationHarness.Decode(fourth).Updates.Single();
        Assert.Equal(new[] { SnapshotComponentId.Position, CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Vitals.VitalPools>() }.Order(), ReplicationTestKit.EntryIds(update.Components.Span));
        Assert.Equal(2, ReplicationTestKit.EntryIds(update.Components.Span).Length);

        Assert.True(CryBits.Contracts.Modules.ComponentBytes.TryRead(
            FindEntry(update.Components.Span, CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Vitals.VitalPools>()),
            out VitalPools vitals));
        Assert.Equal(5, vitals.Hp);
    }

    [Fact]
    public void DespawnFollowsAnAcknowledgedSpawn()
    {
        var harness = new ReplicationHarness();
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        SnapshotBuildResult first = harness.Tick();
        WireEntityId alias = harness.AliasOf(npc);
        harness.Ack(first.SnapshotSequence);

        SnapshotBuildResult second = harness.Tick(zone => ReplicationTestKit.Despawn(zone, npc));

        Assert.Equal(SnapshotBuildStatus.Delta, second.Status);
        Assert.Equal(1, second.DespawnCount);
        Assert.Equal(0, second.SpawnCount);

        SnapshotReadResult decoded = ReplicationHarness.Decode(second);
        Assert.Equal(alias, decoded.Despawns.Single().Id);
        Assert.Empty(decoded.Updates);
    }

    [Fact]
    public void MixedSnapshotCarriesSpawnsUpdatesAndDespawns()
    {
        var harness = new ReplicationHarness();
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        EntityHandle doomed = ReplicationTestKit.NewGroundItem(harness.Zone, 12, 10);
        SnapshotBuildResult first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        SnapshotBuildResult second = harness.Tick(zone =>
        {
            ReplicationTestKit.Move(zone, npc, 12, 10);
            ReplicationTestKit.Despawn(zone, doomed);
            ReplicationTestKit.NewGroundItem(zone, 13, 10);
        });

        Assert.Equal(SnapshotBuildStatus.Delta, second.Status);
        Assert.Equal(1, second.SpawnCount);
        Assert.Equal(1, second.UpdateCount);
        Assert.Equal(1, second.DespawnCount);

        SnapshotReadResult decoded = ReplicationHarness.Decode(second);
        Assert.True(decoded.Success);
        Assert.Single(decoded.Spawns);
        Assert.Single(decoded.Updates);
        Assert.Single(decoded.Despawns);
    }

    [Fact]
    public void ASpawnMissingARequiredComponentIsAnInvariantFailure()
    {
        var harness = new ReplicationHarness();
        EntityHandle broken = harness.Zone.World.Create(EntityKey.New());
        _ = harness.Zone.World.Add(broken, ReplicationTestKit.Place(11, 10));
        _ = harness.Zone.World.Add(broken, new NpcState(ReplicationTestKit.NpcId, EntityHandle.None, 0, 0));
        ReplicationTestKit.Index(harness.Zone, broken);

        SnapshotBuildResult result = harness.Tick();

        Assert.Equal(SnapshotBuildStatus.Invariant, result.Status);
        Assert.Equal(SnapshotErrorCode.SpawnMissingRequiredComponent, result.Error.Code);
        Assert.True(result.Payload.IsEmpty);
    }

    [Fact]
    public void NDeltasAreProducedAfterTheKeyframeIsAcknowledged()
    {
        var harness = new ReplicationHarness();
        SnapshotBuildResult keyframe = harness.Tick();
        harness.Ack(keyframe.SnapshotSequence);

        SnapshotBuildResult delta = harness.Tick();

        Assert.Equal(SnapshotBuildStatus.Delta, delta.Status);
        Assert.False(delta.IsKeyframe);
        Assert.Equal(keyframe.SnapshotSequence, delta.BaselineSequence);
    }

    [Fact]
    public void EncodingDoesNotMutateTheObserverAliasState()
    {
        var harness = new ReplicationHarness();
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        SnapshotBuildResult first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        WireEntityId[] assigned = [.. harness.Observer.AssignedAliases];
        int issued = harness.Observer.Aliases.Issued;
        int count = harness.Observer.Aliases.Count;

        _ = harness.Builder.Build(harness.Observer);

        Assert.Equal(assigned, harness.Observer.AssignedAliases);
        Assert.Equal(issued, harness.Observer.Aliases.Issued);
        Assert.Equal(count, harness.Observer.Aliases.Count);
        Assert.True(harness.Observer.IsVisible(npc));
    }

    [Fact]
    public void IdenticalInputProducesIdenticalBytes()
    {
        static (SnapshotBuildResult Result, ReplicationHarness Harness) Run()
        {
            var harness = new ReplicationHarness();
            var npcKey = new EntityKey(Guid.Parse("01010101-0101-0101-0101-010101010101"));
            var itemKey = new EntityKey(Guid.Parse("02020202-0202-0202-0202-020202020202"));
            EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 11, 10, key: npcKey);
            _ = ReplicationTestKit.NewGroundItem(harness.Zone, 12, 10, itemKey);

            SnapshotBuildResult first = harness.Tick();
            harness.Ack(first.SnapshotSequence);
            SnapshotBuildResult second = harness.Tick(zone => ReplicationTestKit.Move(zone, npc, 11, 11));
            return (second, harness);
        }

        (SnapshotBuildResult left, _) = Run();
        (SnapshotBuildResult right, _) = Run();

        Assert.Equal(left.Payload.ToArray(), right.Payload.ToArray());
        Assert.Equal(left.SnapshotSequence, right.SnapshotSequence);
    }

    [Fact]
    public void ADeltaNeverSpawnsAnEntityTwice()
    {
        var harness = new ReplicationHarness();
        SnapshotBuildResult first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        SnapshotBuildResult second = harness.Tick();

        Assert.Equal(0, second.SpawnCount);
        Assert.Equal(0, second.DeferredCount);
    }


    [Fact]
    public void AKeyframeIsByteDeterministicWithExplicitKeys()
    {
        static SnapshotBuildResult Run()
        {
            var harness = new ReplicationHarness(
                localPlayerKey: new EntityKey(Guid.Parse("03030303-0303-0303-0303-030303030303")));
            _ = ReplicationTestKit.NewNpc(
                harness.Zone,
                11,
                10,
                key: new EntityKey(Guid.Parse("04040404-0404-0404-0404-040404040404")));
            _ = ReplicationTestKit.NewGroundItem(
                harness.Zone,
                12,
                10,
                new EntityKey(Guid.Parse("05050505-0505-0505-0505-050505050505")));

            SnapshotBuildResult first = harness.Tick();
            Assert.Equal(SnapshotBuildStatus.Keyframe, first.Status);
            return first;
        }

        SnapshotBuildResult left = Run();
        SnapshotBuildResult right = Run();

        Assert.Equal(left.Payload.ToArray(), right.Payload.ToArray());
        Assert.Equal(left.SnapshotSequence, right.SnapshotSequence);
        Assert.Equal(left.SpawnCount, right.SpawnCount);
    }

    [Fact]
    public void AnEffectSpawnCarriesPositionAndAppearanceOnly()
    {
        var harness = new ReplicationHarness();
        EntityHandle effect = ReplicationTestKit.NewEffect(harness.Zone, 11, 10);

        SnapshotReadResult decoded = ReplicationHarness.Decode(harness.Tick());

        EntitySpawnSnapshot spawn = decoded.Spawns
            .Single(record => record.Key == harness.Zone.World.Entities.Key(effect));
        Assert.Equal(EntityKind.Effect, spawn.Kind);
        Assert.Equal(
            new[] { SnapshotComponentId.Position, SnapshotComponentId.Appearance },
            ReplicationTestKit.EntryIds(spawn.Components.Span));
    }

    [Fact]
    public void AnOwnerUpdateCarriesThePrivateSheetAndAnotherPlayersDoesNot()
    {
        var harness = new ReplicationHarness();
        EntityHandle other = ReplicationTestKit.NewPlayer(harness.Zone, 11, 10, "Other");
        SnapshotBuildResult first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        SnapshotBuildResult second = harness.Tick(zone =>
        {
            ReplicationTestKit.SetInventorySlot(zone, harness.LocalPlayer, 1, 4);
            ReplicationTestKit.SetInventorySlot(zone, other, 1, 9);
        });

        EntityUpdateSnapshot update = Assert.Single(ReplicationHarness.Decode(second).Updates);
        Assert.Equal(harness.AliasOf(harness.LocalPlayer), update.Id);
        Assert.Equal(
            new[] { SnapshotComponentId.Inventory },
            ReplicationTestKit.EntryIds(update.Components.Span));
        Assert.True(WireSets.TryReadOver(
            FindEntry(update.Components.Span, SnapshotComponentId.Inventory),
            InventoryState.Empty,
            out InventoryState inventory));
        Assert.Equal(4, inventory.GetSlot(1).Amount);
    }

    [Fact]
    public void AnUnencodableEntityIsQuarantinedInsteadOfStallingTheObserver()
    {
        var harness = new ReplicationHarness(
            flowPolicy: new SnapshotClientFlowPolicy { QuarantineAfterFailures = 2 });
        EntityHandle broken = harness.Zone.World.Create(EntityKey.New());
        _ = harness.Zone.World.Add(broken, ReplicationTestKit.Place(11, 10));
        _ = harness.Zone.World.Add(broken, new NpcState(ReplicationTestKit.NpcId, EntityHandle.None, 0, 0));
        ReplicationTestKit.Index(harness.Zone, broken);

        SnapshotBuildResult first = harness.Tick();

        Assert.Equal(SnapshotBuildStatus.Invariant, first.Status);
        Assert.Equal(SnapshotErrorCode.SpawnMissingRequiredComponent, first.Error.Code);

        // The second consecutive failure reaches the threshold, so the alias is quarantined and the same
        // build succeeds without it.
        SnapshotBuildResult second = harness.Tick();
        Assert.Equal(SnapshotBuildStatus.Keyframe, second.Status);
        Assert.Equal(1, second.Flow.QuarantinedEntities);

        SnapshotBuildResult third = harness.Tick();
        Assert.Equal(SnapshotBuildStatus.Keyframe, third.Status);
        Assert.True(third.SpawnCount >= 1);
        Assert.Equal(1, third.Flow.QuarantinedEntities);
        Assert.True(harness.Builder.TryGetLedger(harness.Session, out var ledger));
        Assert.Equal(1, ledger.QuarantinedCount);
        Assert.True(ledger.IsQuarantined(harness.AliasOf(broken)));
    }

    [Fact]
    public void PendingSpawnsAreReportedOnlyOnceTheSpawnIsEncoded()
    {
        var harness = new ReplicationHarness();
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        harness.Sync();
        Assert.Contains(npc, harness.Observer.PendingSpawns.ToArray());

        _ = harness.Tick();

        Assert.Empty(harness.Observer.PendingSpawns.ToArray());
        Assert.True(harness.Observer.IsVisible(npc));
    }

    [Fact]
    public void ADeferredSpawnStaysPending()
    {
        var harness = new ReplicationHarness(
            radiusChunks: 2,
            budget: new SnapshotBandwidthPolicy(1, 1));
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        harness.Sync();

        SnapshotBuildResult result = harness.Tick();

        Assert.Equal(1, result.DeferredCount);
        Assert.Contains(npc, harness.Observer.PendingSpawns.ToArray());
    }

    [Fact]
    public void AFailedEncodeDoesNotReportTheSpawn()
    {
        var harness = new ReplicationHarness();
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        harness.Sync();

        var builder = new SnapshotBuilder(
            harness.Zone,
            ReplicationTestKit.Projection(),
            codecOptions: new SnapshotCodecOptions(
                64,
                SnapshotCodecOptions.MaxEntitiesPerSectionDefault,
                SnapshotCodecOptions.MaxComponentsPerEntityDefault,
                SnapshotSpawnPolicy.Default));

        SnapshotBuildResult result = builder.Build(harness.Observer);

        Assert.Equal(SnapshotBuildStatus.Invariant, result.Status);
        Assert.Equal(SnapshotErrorCode.OversizeSnapshot, result.Error.Code);

        // The spawns were collected but the payload was never written, so the interest queue must still
        // hold them: a failed encode reports nothing.
        Assert.Contains(npc, harness.Observer.PendingSpawns.ToArray());
        Assert.Contains(harness.LocalPlayer, harness.Observer.PendingSpawns.ToArray());
        Assert.False(builder.TryGetLedger(harness.Session, out var ledger) && ledger.Backlog > 0);
    }

    [Fact]
    public void BuildingWhileTheTickIsOpenIsRejected()
    {
        var harness = new ReplicationHarness();
        harness.Zone.BeginTick(harness.Zone.Tick.Next, harness.Content);

        try
        {
            Assert.Throws<InvalidOperationException>(() => harness.Builder.Build(harness.Observer));
        }
        finally
        {
            harness.Zone.AbortTick();
        }
    }

    [Fact]
    public void AForeignObserverIsRejected()
    {
        var harness = new ReplicationHarness();
        using var other = new SnapshotBuilderScope();

        Assert.Throws<ArgumentException>(() => other.Builder.Build(harness.Observer));
    }

    [Theory]
    [InlineData((ushort)65)]
    [InlineData((ushort)200)]
    public void A_visible_component_is_sent_whatever_its_number_is(ushort number)
    {
        var model = new GameBuilder()
            .Add<RpgShared>()
            .AddServer<RpgServer>()
            .Add(new FarModule(number))
            .Build()
            .Server();
        var harness = new ReplicationHarness(game: model);
        EntityHandle other = ReplicationTestKit.NewPlayer(harness.Zone, 10, 11, "Other");
        harness.Zone.World.Components.Register<FarMark>(number);
        harness.Zone.World.Add(other, new FarMark(1));

        SnapshotBuildResult first = harness.Tick();
        EntitySpawnSnapshot spawn = ReplicationHarness.Decode(first).Spawns
            .Single(record => record.Key == harness.Zone.World.Entities.Key(other));
        Assert.Contains(number, ReplicationTestKit.EntryIds(spawn.Components.Span));

        harness.Ack(first.SnapshotSequence);
        SnapshotBuildResult second = harness.Tick(zone =>
        {
            using var write = zone.World.Write<FarMark>(other);
            write.Value = new FarMark(2);
        });

        EntityUpdateSnapshot update = ReplicationHarness.Decode(second).Updates.Single();
        Assert.Equal(new[] { number }, ReplicationTestKit.EntryIds(update.Components.Span));
    }

    private static byte[] FindEntry(ReadOnlySpan<byte> set, ushort componentId)
    {
        var offset = 0;
        while (set.Length - offset >= 4)
        {
            ushort id = BinaryPrimitives.ReadUInt16LittleEndian(set[offset..]);
            ushort length = BinaryPrimitives.ReadUInt16LittleEndian(set[(offset + 2)..]);
            if (id == componentId)
            {
                return set.Slice(offset + 4, length).ToArray();
            }

            offset += 4 + length;
        }

        throw new Xunit.Sdk.XunitException($"Component {componentId} is not in the set.");
    }

    /// <summary>A second zone and builder, used to prove the builder refuses a foreign observer.</summary>
    private sealed class SnapshotBuilderScope : IDisposable
    {
        public SnapshotBuilderScope()
        {
            Zone = ReplicationTestKit.NewZone(zoneId: new ZoneId(Guid.Parse("abababab-0000-0000-0000-000000000000")));
            Builder = new SnapshotBuilder(Zone, ReplicationTestKit.Projection());
        }

        public CryBits.Simulation.Zones.ZoneState Zone { get; }

        public SnapshotBuilder Builder { get; }

        public void Dispose()
        {
        }
    }

    [Component("test.far_mark", SeenBy = Audience.Everyone)]
    private readonly record struct FarMark(int Value);

    private sealed class FarModule(ushort number) : IGameModule
    {
        public void Configure(GameBuilder game) => game.AddComponent<FarMark>("test.far_mark", number);
    }
}
