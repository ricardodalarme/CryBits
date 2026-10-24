using CryBits.Core.Ids;
using CryBits.Server.Composition;
using CryBits.Server.Ingress;
using CryBits.Server.Interest;
using CryBits.Server.Observability;
using CryBits.Server.Options;
using CryBits.Server.Persistence;
using CryBits.Server.Replication;
using CryBits.Server.Sessions;
using CryBits.Server.Tests.Composition;
using CryBits.Server.Ticking;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CryBits.Server.Tests.Integration;

/// <summary>
/// Covers the composed runtime graph: what it resolves, what it must not do while resolving, and how a
/// tick fault reads as health (ADR-055).
/// </summary>
public sealed class RuntimeCompositionTests
{
    [Fact]
    public async Task Composition_resolves_the_tick_graph_without_binding_a_socket()
    {
        await using var provider = ServerCompositionTests.BuildProvider();

        var host = provider.GetRequiredService<ServerTickHost>();

        Assert.IsType<ServerTickHost>(provider.GetRequiredService<IServerTickHost>());
        Assert.IsType<GameplayCommandMessageDecoder>(provider.GetRequiredService<ICommandMessageDecoder>());
        Assert.NotNull(provider.GetRequiredService<InterestManager>());
        Assert.NotNull(provider.GetRequiredService<IServerZoneLayout>());
        Assert.NotNull(provider.GetRequiredService<TickCharacterPersistence>());
        Assert.NotNull(provider.GetRequiredService<TickCharacterSessionPersistence>());

        // A bound decoder means a command frame is never silently rejected as an unknown message.
        Assert.DoesNotContain(
            provider.GetServices<ICommandMessageDecoder>(),
            decoder => decoder is UnboundCommandMessageDecoder);
        Assert.True(provider.GetRequiredService<ServerRuntime>().Status.CommandDecoderBound);

        // Resolving the graph must not start a loop, create a zone, or bind a listener.
        Assert.False(host.IsRunning);
        Assert.Equal(0, host.ZoneCount);
        Assert.Equal(0, host.ObserverCount);
        Assert.False(provider.GetRequiredService<ServerRuntime>().Status.IsRunning);
    }

    [Fact]
    public async Task A_tick_fault_degrades_but_does_not_read_as_not_running()
    {
        // ADR-055: a recoverable tick fault is an abort-and-resume event. The listener and session loops
        // still run, the tick keeps its cadence, and the health verdict degrades instead of failing.
        var tick = new RecordingTickHost([]) { FaultedTickCount = 3 };
        var runtime = new ServerRuntime(
            new FakeTransportFactory(),
            new FakeSessionManager(),
            new RecordingWorldRuntime(),
            new RecordingSnapshotService(),
            new RecordingPersistenceWorker(),
            new FakeAdminService(),
            new ServerMetrics(),
            Array.Empty<CryBits.Server.Content.IContentAgent>(),
            Microsoft.Extensions.Options.Options.Create(
                new ServerOptions
                {
                    ConnectionString = "Data Source=:memory:",
                    Persistence = new ServerPersistenceOptions { Provider = ServerPersistenceProvider.Sqlite },
                }),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ServerRuntime>.Instance,
            tickHealth: [new FakeTickHealth { FaultedTickCount = 3 }],
            tick: tick);

        await runtime.StartAsync(TestContext.Current.CancellationToken);

        var status = runtime.Status;

        Assert.True(status.IsRunning);
        Assert.True(status.Accepting);
        Assert.Equal(3, status.TickFaults);
        Assert.Equal(ServerHealth.Degraded, ServerHealthPolicy.Evaluate(status).Status);

        await runtime.StopAsync(TestContext.Current.CancellationToken);
        await runtime.DisposeAsync();
    }

    private sealed class FakeTickHealth : ITickHealth
    {
        public bool HasFaulted => FaultedTickCount > 0;

        public long FaultedTickCount { get; init; }

        public CryBits.Core.Time.Tick LastTick => CryBits.Core.Time.Tick.Zero;
    }
}
