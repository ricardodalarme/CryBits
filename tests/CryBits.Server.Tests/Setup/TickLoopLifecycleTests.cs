using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Registration;
using CryBits.Server.Metrics;
using CryBits.Server.Operations;
using CryBits.Server.Options;
using CryBits.Server.Replication;
using CryBits.Server.Replication.Events;
using CryBits.Server.Replication.Interest;
using CryBits.Server.Replication.Snapshots;
using CryBits.Server.Saving;
using CryBits.Server.Sessions;
using CryBits.Server.Sessions.Commands;
using CryBits.Server.Setup;
using CryBits.Server.Tests.Integration;
using CryBits.Server.Tests.Ticking;
using CryBits.Server.Ticking;
using CryBits.Server.Zones;
using CryBits.Simulation.Game;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.State;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace CryBits.Server.Tests.Setup;

/// <summary>
/// Covers the composed tick host's lifecycle contract: it is single-use, its release is idempotent, and a
/// zone definition is validated when it is created instead of at the first tick.
/// </summary>
public sealed class TickLoopLifecycleTests
{
    [Fact]
    public async Task Restarting_a_stopped_host_is_refused()
    {
        var zoneId = new ZoneId(TickTestKit.ZoneA);
        var host = NewHost(new TestServerZoneLayout([ValidDefinition(zoneId)]));

        await host.StartAsync(TestContext.Current.CancellationToken);
        Assert.True(host.IsRunning);

        await host.StopAsync(TestContext.Current.CancellationToken);
        Assert.False(host.IsRunning);

        // The zones belong to the world runtime, which releases them during the same shutdown, so a
        // restarted host would tick an empty map. Refusing is the documented single-use contract.
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            host.StartAsync(TestContext.Current.CancellationToken)
        );

        Assert.Contains("single-use", error.Message, StringComparison.Ordinal);
        Assert.False(host.IsRunning);
    }

    [Fact]
    public async Task Releasing_the_sessions_twice_is_safe()
    {
        using var harness = new RuntimeHarness();
        _ = harness.SpawnPlayer();
        var session = await harness.JoinAsync();
        harness.Tick();

        Assert.Equal(1, harness.Host.ObserverCount);

        await harness.Host.ReleaseSessionsAsync(TestContext.Current.CancellationToken);
        await harness.Host.ReleaseSessionsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, harness.Host.ObserverCount);
        Assert.Equal(0, harness.Interest.ObserverCount);
        Assert.Equal(0, harness.Persistence.Roster.BoundCharacterCount);
        Assert.Equal(SessionState.Active, session.Actor.State);
    }

    [Fact]
    public void A_zone_definition_without_a_factory_is_rejected_when_it_is_created()
    {
        var error = Assert.Throws<ArgumentNullException>(() => ZoneDefinition.Create(TestData.Zone));

        Assert.Equal("factory", error.ParamName);
    }

    [Fact]
    public void An_empty_zone_identity_is_rejected_when_it_is_created()
    {
        var zone = TickTestKit.NewZone(TickTestKit.ZoneA);

        var error = Assert.Throws<ArgumentException>(() => ZoneDefinition.Create(default, 0, systems: null, _ => zone));

        Assert.Equal("zone", error.ParamName);
    }

    [Fact]
    public void A_hand_built_definition_without_a_factory_is_rejected_by_the_host()
    {
        // The positional record constructor bypasses Create, so the host validates the layout it is given.
        var definition = new ZoneDefinition(
            new ZoneId(Guid.CreateVersion7()),
            0,
            Array.Empty<SystemDescriptor>(),
            null
        );

        var error = Assert.Throws<ArgumentException>(() => NewHost(new TestServerZoneLayout([definition])));

        Assert.Contains("declares no factory", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_day_each_tick_saw_is_recorded_across_midnight()
    {
        var path = Path.GetTempFileName();
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch.AddDays(100).AddSeconds(-1));
        var day = new UtcGameDay(time);
        using (var recorder = new TickRecorder(path))
        {
            var host = NewHost(
                new TestServerZoneLayout([
                    ValidDefinition(new ZoneId(Guid.Parse("10000000-0000-4000-8000-000000000001"))),
                ]),
                recorder,
                day
            );
            host.Execute(new Tick(1));
            host.Execute(new Tick(2));
            time.Advance(TimeSpan.FromSeconds(2));
            host.Execute(new Tick(3));
        }

        var days = File.ReadAllLines(path)
            .Select(static line =>
                System.Text.Json.JsonSerializer.Deserialize<RecordingEvent>(line, RecordingEvent.Json)
            )
            .OfType<RecordedDay>()
            .ToArray();
        File.Delete(path);
        Assert.Equal([new RecordedDay(1, 99), new RecordedDay(3, 100)], days);

        // A held day ignores the clock, which is how a replay keeps the recorded one.
        day.Hold(7);
        time.Advance(TimeSpan.FromDays(3));
        Assert.False(day.Sample());
        Assert.Equal(7, day.Today);
    }

    [Fact]
    public async Task Changed_content_goes_live_at_the_next_tick_and_disconnects_players()
    {
        using var harness = new RuntimeHarness();
        _ = harness.SpawnPlayer();
        var session = await harness.JoinAsync();
        harness.Tick();
        var before = harness.Readiness.ContentRevision;
        var next = TickTestKit
            .NewContent()
            .WithRevision(new ContentRevision(Guid.Parse("a3000000-0000-4000-8000-000000000002")));

        harness.Readiness.Change(next);
        Assert.Equal(before, harness.Readiness.ContentRevision);
        harness.Tick();

        Assert.Equal(next.Revision, harness.Readiness.ContentRevision);
        Assert.Equal(SessionCloseReason.ContentChanged, session.Actor.AbortReason);
    }

    private static ZoneDefinition ValidDefinition(ZoneId zone) =>
        ZoneDefinition.Create(zone, 0, systems: null, _ => TickTestKit.NewZone(zone.Value));

    private static TickLoop NewHost(IZoneLayout layout, TickRecorder? recorder = null, UtcGameDay? gameDay = null)
    {
        var interest = new InterestManager();
        var worker = new LoopbackPersistenceWorker();

        return TickLoopBuilder.Build(
            new FakeSessionManager(),
            new RecordingWorldRuntime(),
            new ContentHost(),
            layout,
            interest,
            new SessionCommandQueue(16),
            new GameplayCommandMessageDecoder(interest),
            new TickCharacterPersistence(worker, new TickRate(30)),
            new SnapshotService(),
            new StopwatchMonotonicClock(),
            new ServerMetrics(),
            Microsoft.Extensions.Options.Options.Create(new ServerOptions { TickRate = 30 }),
            NullLoggerFactory.Instance,
            tickMetrics: new TickMetrics(),
            presence: null,
            spawnRequests: new CharacterSpawnQueue(),
            spawner: new CharacterSpawner(),
            moduleEvents: new ModuleEventDispatcher(RpgServer.CreateDefaultGame()),
            parties: null,
            adminTeleports: new AdminTeleportQueue(),
            recorder: recorder,
            gameDay: gameDay,
            claims: null,
            variables: null,
            states: new SavedStates([]),
            game: RpgServer.CreateDefaultGame().Server(),
            deletedCharacters: null,
            online: null,
            staffProfiles: null,
            moderation: null
        );
    }
}
