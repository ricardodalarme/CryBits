using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Localization;
using CryBits.Contracts.Modules.Wire;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Registration;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Summons;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Networking.Messages;
using CryBits.Server.Replication.Events;
using CryBits.Simulation.Buffers;

namespace CryBits.Server.Tests.Replication;

/// <summary>Covers what other players learn about a summon on the wire.</summary>
[Collection(ReplicationCollection.Name)]
public sealed class SummonReplicationTests
{
    private static readonly ContentId<SummonDefinition> SummonId = new(
        Guid.Parse("a2305000-0000-4000-8000-000000000001")
    );

    /// <summary>A summon is drawn from its NPC template without sending its owner binding, and despawns cleanly.</summary>
    [Fact]
    public void Summon_reaches_another_player_as_an_npc_without_its_owner_binding()
    {
        var harness = new ReplicationHarness(content: SummonContent());
        var owner = ReplicationTestKit.NewPlayer(harness.Zone, 9, 10, "Owner");
        var ownerKey = harness.Zone.World.Entities.Key(owner);
        var summon = harness.Zone.World.Create(EntityKey.New());
        harness.Zone.World.Add(summon, ReplicationTestKit.Place(11, 10));
        harness.Zone.World.Add(summon, new MovementState(0, MovementMode.Walk, 64, false));
        harness.Zone.World.Add(summon, new VitalPools(80, 0, 80, 0));
        harness.Zone.World.Add(
            summon,
            new NpcState(ReplicationTestKit.NpcId, EntityHandle.None, SummonState.SpawnIndex, 0)
        );
        harness.Zone.World.Add(summon, new Aggro(EntityHandle.None, 0, 0));
        harness.Zone.World.Add(summon, new AttackState(EntityHandle.None, 0, 10));
        harness.Zone.World.Add(summon, new SummonState(SummonId, owner, ownerKey, 1000, SummonOrder.Follow));
        ReplicationTestKit.Index(harness.Zone, summon);
        var summonKey = harness.Zone.World.Entities.Key(summon);

        var build = harness.Tick();
        var read = ReplicationHarness.Decode(build);
        Assert.True(read.Success);
        var spawn = Assert.Single(read.Spawns, candidate => candidate.Key == summonKey);
        var components = ReplicationTestKit.EntryIds(spawn.Components.Span);
        Assert.Contains(Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<NpcState>(), components);
        Assert.DoesNotContain(
            Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<SummonState>(),
            components
        );

        ReplicationTestKit.Despawn(harness.Zone, summon);
        _ = harness.Tick();
        Assert.Contains(summon, harness.Observer.Left.ToArray());
        var after = ReplicationHarness.Decode(harness.Tick());
        Assert.DoesNotContain(after.Spawns, candidate => candidate.Key == summonKey);
    }

    /// <summary>A damage fact clears an unseen owner credit so the observer still receives the summon's hit.</summary>
    [Fact]
    public void Damage_fact_clears_credit_the_observer_cannot_see()
    {
        var harness = new ReplicationHarness(content: SummonContent());
        var summon = harness.Zone.World.Create(EntityKey.New());
        harness.Zone.World.Add(summon, ReplicationTestKit.Place(11, 10));
        harness.Zone.World.Add(summon, new MovementState(0, MovementMode.Walk, 64, false));
        harness.Zone.World.Add(summon, new VitalPools(80, 0, 80, 0));
        harness.Zone.World.Add(
            summon,
            new NpcState(ReplicationTestKit.NpcId, EntityHandle.None, SummonState.SpawnIndex, 0)
        );
        ReplicationTestKit.Index(harness.Zone, summon);
        var victim = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);
        var owner = ReplicationTestKit.NewPlayer(harness.Zone, 100, 100, "Owner");
        harness.Sync();

        var fact = new DamageDealtEvent(summon, victim, 10, false, new Core.Time.Tick(3), Credit: owner);
        var dispatcher = new ModuleEventDispatcher(RpgServer.CreateDefaultGame());
        var accumulator = new TickEventAccumulator();
        dispatcher.RegisterCaptures(accumulator);
        var events = new EventBuffer();
        events.BeginPhase();
        events.Emit(in fact);
        events.EndPhase();
        accumulator.Capture(events);

        var frames = new List<ModuleEvent>();
        _ = dispatcher.Dispatch(harness.Observer, harness.LocalPlayer, accumulator, 3, frames.Add);
        var frame = Assert.Single(frames);
        Assert.True(WireContract.TryRead(frame.Payload.Span, out DamageDealtEvent delivered));
        Assert.True(!delivered.Attacker.IsNone);
        Assert.True(!delivered.Victim.IsNone);
        Assert.Null(delivered.Credit);
    }

    private static ContentSnapshot SummonContent()
    {
        var content = ReplicationTestKit.NewContent();
        var summon = new SummonDefinition
        {
            Id = SummonId,
            Name = new LocalizationKey("summon.test.name"),
            Description = new LocalizationKey("summon.test.description"),
            Npc = ReplicationTestKit.NpcId,
            DurationTicks = 600,
            MaxPerOwner = 1,
            Order = SummonOrder.Follow,
            AttacksOwnerTarget = true,
        };
        var definitions = content.Definitions with { Summons = new DefinitionCatalog<SummonDefinition>([summon]) };
        return new ContentSnapshot(
            content.Revision,
            content.SchemaVersion,
            definitions,
            content.Maps,
            content.Assets,
            content.Rules,
            content.Localization
        );
    }
}
