using CryBits.Contracts.Components;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Server.Sessions;
using CryBits.Server.Tests.Ingress;
using CryBits.Server.Tests.Replication;
using CryBits.Server.Ticking;
using CryBits.Simulation.Scheduling;

namespace CryBits.Server.Tests.Integration;

/// <summary>ADR-069: a faulted zone is discarded and rebuilt; nothing half-applied survives.</summary>
public sealed class ZoneRestartTests
{
    /// <summary>Damages every entity and then throws, while <see cref="Armed"/>.</summary>
    [System(Phase = SystemPhase.Simulation, Writes = [typeof(Vitals)])]
    private sealed class HalfWriteThenThrowSystem : ISystem
    {
        public bool Armed { get; set; }

        public void Execute(in SystemContext context)
        {
            if (!Armed)
            {
                return;
            }

            foreach (var handle in context.World.Entities.Alive())
            {
                using var write = context.World.Write<Vitals>(handle);
                write.Value = write.Value with { Hp = 1 };
                throw new InvalidOperationException("Fails after the first write.");
            }

            throw new InvalidOperationException("Fails in an empty zone.");
        }
    }

    [Fact]
    public async Task A_faulted_zone_is_rebuilt_without_the_half_applied_change_and_disconnects_its_players()
    {
        var system = new HalfWriteThenThrowSystem();
        using var harness = new RuntimeHarness(layout: Layout(system));
        harness.Tick();
        var broken = harness.LiveZone;
        _ = harness.SpawnPlayer();
        JoinedSession session = await harness.JoinAsync();
        harness.Tick();

        system.Armed = true;
        TickResult result = harness.Tick();

        Assert.Equal(1, result.ZonesFaulted);
        Assert.NotSame(broken, harness.LiveZone);
        Assert.Equal(0, harness.LiveZone.World.Entities.AliveCount);
        Assert.Equal(SessionCloseReason.InternalError, session.Actor.AbortReason);
        Assert.Equal(0, harness.Host.ObserverCount);

        system.Armed = false;
        Assert.Equal(1, harness.Tick().ZonesTicked);
    }

    [Fact]
    public async Task Restarting_a_faulted_zone_releases_its_live_escrows()
    {
        var system = new HalfWriteThenThrowSystem();
        using var harness = new RuntimeHarness(systems: [system]);
        harness.Tick();
        _ = harness.SpawnPlayer(10, 10);
        JoinedSession session = await harness.JoinAsync();
        harness.Tick();

        var owner = TestData.Character();
        var item = owner.State.Inventory[0].Item;
        var groundKey = new EntityKey(Guid.CreateVersion7());
        var drop = new CryBits.Simulation.Systems.GroundItems.ItemDropCustody(
            TestData.Zone,
            groundKey,
            IngressTestKit.PlayerKey,
            0,
            item,
            1,
            new Tick(1),
            InventoryState.Empty.WithSlot(0, new ItemStack(item, 2)))
        {
            MaxStack = 10,
        };
        Assert.True(harness.Persistence.TryRecordDrop(in drop));

        system.Armed = true;
        TickResult result = harness.Tick();

        Assert.Equal(1, result.ZonesFaulted);
        Assert.Equal(SessionCloseReason.InternalError, session.Actor.AbortReason);

        // The stack released with the zone stays a released overlay until the next load consumes it from
        // the row that already carries it, so the owner sees every item exactly once.
        var ticket = harness.Persistence.BeginLoad(owner.Id);
        var reloaded = harness.Persistence.CompleteLoad(in ticket, owner);
        Assert.Equal(3, reloaded.State.Inventory.Single(slot => slot.Slot == 0).Amount);
    }

    [Fact]
    public void A_zone_that_keeps_failing_is_closed()
    {
        var system = new HalfWriteThenThrowSystem { Armed = true };
        using var harness = new RuntimeHarness(layout: Layout(system));

        for (var fault = 0; fault < ServerTickHost.MaxZoneFaults; fault++)
        {
            Assert.Equal(1, harness.Tick().ZonesFaulted);
        }

        Assert.Equal(0, harness.Host.ZoneCount);
        Assert.Null(harness.World.FindZone(TestData.Zone));
        Assert.False(harness.World.CanEnter(TestData.Zone));
    }

    private static TestServerZoneLayout Layout(ISystem system)
    {
        var content = ReplicationTestKit.NewContent();
        return new TestServerZoneLayout(
        [
            ServerZoneDefinition.Create(
                TestData.Zone,
                7,
                [SystemDescriptor.FromInstance(system)],
                _ => ReplicationTestKit.NewZone(content, zoneId: TestData.Zone)),
        ],
        (definition, _) => definition);
    }
}
