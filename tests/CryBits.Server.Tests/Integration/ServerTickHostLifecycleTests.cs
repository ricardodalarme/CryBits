using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Server.Ingress;
using CryBits.Server.Interest;
using CryBits.Server.Observability;
using CryBits.Server.Options;
using CryBits.Server.Persistence;
using CryBits.Server.Replication;
using CryBits.Server.Sessions;
using CryBits.Server.Tests.Ticking;
using CryBits.Server.Ticking;
using CryBits.Server.World;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CryBits.Server.Tests.Integration;

/// <summary>
/// Covers the composed tick host's lifecycle contract: it is single-use, its release is idempotent, and a
/// zone definition is validated when it is created instead of at the first tick.
/// </summary>
public sealed class ServerTickHostLifecycleTests
{
    [Fact]
    public async Task Restarting_a_stopped_host_is_refused()
    {
        var zone = TickTestKit.NewZone(TickTestKit.ZoneA);
        var host = NewHost(new TestServerZoneLayout([ValidDefinition(zone.Id, zone)]));

        await host.StartAsync(TestContext.Current.CancellationToken);
        Assert.True(host.IsRunning);

        await host.StopAsync(TestContext.Current.CancellationToken);
        Assert.False(host.IsRunning);

        // The zones belong to the world runtime, which releases them during the same shutdown, so a
        // restarted host would tick an empty map. Refusing is the documented single-use contract.
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => host.StartAsync(TestContext.Current.CancellationToken));

        Assert.Contains("single-use", error.Message, StringComparison.Ordinal);
        Assert.False(host.IsRunning);
    }

    [Fact]
    public async Task Releasing_the_sessions_twice_is_safe()
    {
        using var harness = new RuntimeHarness();
        _ = harness.SpawnPlayer();
        JoinedSession session = await harness.JoinAsync();
        harness.Tick();

        Assert.Equal(1, harness.Host.ObserverCount);

        await harness.Host.ReleaseSessionsAsync(TestContext.Current.CancellationToken);
        await harness.Host.ReleaseSessionsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, harness.Host.ObserverCount);
        Assert.Equal(0, harness.Interest.ObserverCount);
        Assert.Equal(0, harness.Persistence.BoundCharacterCount);
        Assert.Equal(SessionState.Active, session.Actor.State);
    }

    [Fact]
    public void A_zone_definition_without_a_factory_is_rejected_when_it_is_created()
    {
        var error = Assert.Throws<ArgumentNullException>(() => ServerZoneDefinition.Create(TestData.Zone));

        Assert.Equal("factory", error.ParamName);
    }

    [Fact]
    public void An_empty_zone_identity_is_rejected_when_it_is_created()
    {
        var zone = TickTestKit.NewZone(TickTestKit.ZoneA);

        var error = Assert.Throws<ArgumentException>(
            () => ServerZoneDefinition.Create(default, 0, systems: null, _ => zone));

        Assert.Equal("zone", error.ParamName);
    }

    [Fact]
    public void A_hand_built_definition_without_a_factory_is_rejected_by_the_host()
    {
        // The positional record constructor bypasses Create, so the host validates the layout it is given.
        var definition = new ServerZoneDefinition(
            new ZoneId(Guid.CreateVersion7()),
            0,
            Array.Empty<SystemDescriptor>(),
            null);

        var error = Assert.Throws<ArgumentException>(() => NewHost(new TestServerZoneLayout([definition])));

        Assert.Contains("declares no factory", error.Message, StringComparison.Ordinal);
    }

    private static ServerZoneDefinition ValidDefinition(ZoneId zone, ZoneState state) =>
        ServerZoneDefinition.Create(zone, 0, systems: null, _ => state);

    private static ServerTickHost NewHost(IServerZoneLayout layout)
    {
        var interest = new InterestManager();
        var worker = new LoopbackPersistenceWorker();

        return new ServerTickHost(
            new FakeSessionManager(),
            new RecordingWorldRuntime(),
            new ContentReadinessState(),
            layout,
            interest,
            new SessionCommandQueue(16),
            new GameplayCommandMessageDecoder(interest),
            new TickCharacterPersistence(worker, new TickRate(30)),
            new CryBits.Server.Snapshots.SnapshotService(),
            new StopwatchMonotonicClock(),
            new ServerMetrics(),
            Microsoft.Extensions.Options.Options.Create(new ServerOptions { TickRate = 30 }),
            NullLoggerFactory.Instance);
    }
}
