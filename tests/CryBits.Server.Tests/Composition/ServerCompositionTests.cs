using CryBits.Net.Abstractions;
using CryBits.Server.Admin;
using CryBits.Server.Auth;
using CryBits.Server.Characters;
using CryBits.Server.Composition;
using CryBits.Server.Ingress;
using CryBits.Server.Interest;
using CryBits.Server.Options;
using CryBits.Server.Persistence;
using CryBits.Server.Replication;
using CryBits.Server.Sessions;
using CryBits.Server.Snapshots;
using CryBits.Server.Ticking;
using CryBits.Server.World;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CryBits.Server.Tests.Composition;

/// <summary>Verifies the composition root resolves the full graph with no ambient state.</summary>
public sealed class ServerCompositionTests
{
    [Fact]
    public async Task Resolves_the_full_graph()
    {
        await using var provider = BuildProvider();

        Assert.NotNull(provider.GetRequiredService<ServerRuntime>());
        Assert.NotNull(provider.GetRequiredService<ISessionManager>());
        Assert.NotNull(provider.GetRequiredService<ISessionActorFactory>());
        Assert.NotNull(provider.GetRequiredService<IWorldRuntime>());
        Assert.NotNull(provider.GetRequiredService<IWorldEntryGate>());
        Assert.NotNull(provider.GetRequiredService<ISnapshotService>());
        Assert.NotNull(provider.GetRequiredService<ICharacterPersistenceWorker>());
        Assert.NotNull(provider.GetRequiredService<IAuthenticationService>());
        Assert.NotNull(provider.GetRequiredService<ICharacterService>());
        Assert.NotNull(provider.GetRequiredService<IAdminService>());
        Assert.NotNull(provider.GetRequiredService<ISessionCommandSink>());
        Assert.NotNull(provider.GetRequiredService<IServerClock>());
        Assert.InRange(provider.GetRequiredService<IOptions<ServerOptions>>().Value.MaxSessions, 1, int.MaxValue);
        Assert.Null(provider.GetRequiredService<ServerRuntime>().ContentAgent);
    }

    [Fact]
    public async Task The_tick_and_the_decoder_share_one_interest_manager()
    {
        await using var provider = BuildProvider();

        var host = provider.GetRequiredService<ServerTickHost>();
        var manager = provider.GetRequiredService<InterestManager>();
        var decoder = Assert.IsType<GameplayCommandMessageDecoder>(
            provider.GetRequiredService<ICommandMessageDecoder>());

        // Two managers would split the alias tables: a command would resolve against an observer the
        // replication step never registered.
        Assert.Same(host.Interest, manager);
        Assert.Same(host.Interest, decoder.Interest);

        // The tick recorder is composed with the graph, so lag, catch-up, and faulted ticks are metered.
        Assert.NotNull(provider.GetRequiredService<TickMetrics>());
    }

    [Fact]
    public async Task Composing_twice_registers_one_tick_health_entry()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var configuration = BuildConfiguration();
        services.AddCryBitsServer(configuration);
        services.AddCryBitsServer(configuration);

        await using var provider = services.BuildServiceProvider();

        var host = provider.GetRequiredService<ServerTickHost>();

        // The runtime sums every ITickHealth it is handed, so a duplicate registration would report each
        // faulted tick twice. The Try* registration keeps composition idempotent.
        Assert.Same(host, Assert.Single(provider.GetServices<ITickHealth>()));
        Assert.Equal(host.FaultedTickCount, provider.GetRequiredService<ServerRuntime>().Status.TickFaults);
    }

    [Fact]
    public async Task Two_containers_hold_independent_options()
    {
        await using var first = BuildProvider(maxSessions: 11);
        await using var second = BuildProvider(maxSessions: 22);

        Assert.Equal(11, first.GetRequiredService<IOptions<ServerOptions>>().Value.MaxSessions);
        Assert.Equal(22, second.GetRequiredService<IOptions<ServerOptions>>().Value.MaxSessions);
    }

    internal static ServiceProvider BuildProvider(int maxSessions = 100)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCryBitsServer(BuildConfiguration(maxSessions));
        return services.BuildServiceProvider();
    }

    internal static IConfiguration BuildConfiguration(int maxSessions = 100) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [$"{ServerOptions.SectionName}:ConnectionString"] = "Data Source=:memory:",
                    [$"{ServerOptions.SectionName}:MaxSessions"] = maxSessions.ToString(),
                    [$"{ServerOptions.SectionName}:Persistence:Provider"] = "Sqlite",
                    [$"{ServerOptions.SectionName}:Network:ListenPort"] = "0",
                })
            .Build();
}

/// <summary>Verifies the documented shutdown order.</summary>
public sealed class ServerRuntimeShutdownTests
{
    [Fact]
    public async Task Shutdown_runs_in_the_documented_order()
    {
        var order = new List<string>();
        var runtime = new ServerRuntime(
            new FakeTransportFactory(order),
            new FakeSessionManager(order),
            new RecordingWorldRuntime(order),
            new RecordingSnapshotService(order),
            new RecordingPersistenceWorker(order),
            new FakeAdminService(),
            new CryBits.Server.Observability.ServerMetrics(),
            Array.Empty<CryBits.Server.Content.IContentAgent>(),
            Microsoft.Extensions.Options.Options.Create(ValidOptions()),
            NullLogger<ServerRuntime>.Instance);

        await runtime.StartAsync(TestContext.Current.CancellationToken);
        await runtime.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(
            ["accepting", "ingress", "snapshots", "persistence", "zones", "transport"],
            order);
    }

    [Fact]
    public async Task Shutdown_stops_the_tick_and_releases_sessions_before_the_flush()
    {
        // ADR-055 and the W7-H contract: stop accepting, complete ingress, stop the tick, drain the
        // sessions and release their observers, then the snapshot seam, the persistence flush, the zones,
        // the content agent, and finally the transport.
        var order = new List<string>();
        var tick = new RecordingTickHost(order);
        var ingress = new RecordingCommandIngress(order);
        var persistence = new RecordingPersistenceWorker(order);
        var content = new RecordingContentAgent(order);

        var runtime = new ServerRuntime(
            new FakeTransportFactory(order),
            new FakeSessionManager(order),
            new RecordingWorldRuntime(order),
            new RecordingSnapshotService(order),
            persistence,
            new FakeAdminService(),
            new CryBits.Server.Observability.ServerMetrics(),
            [content],
            Microsoft.Extensions.Options.Options.Create(ValidOptions()),
            NullLogger<ServerRuntime>.Instance,
            tick: tick,
            commandIngress: ingress);

        await runtime.StartAsync(TestContext.Current.CancellationToken);
        await runtime.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                "content-start",
                "tick-start",
                "accepting",
                "ingress-complete",
                "tick-stop",
                "ingress",
                "tick-release",
                "snapshots",
                "persistence",
                "zones",
                "content-stop",
                "transport",
            ],
            order);

        Assert.True(tick.Released);
        Assert.True(ingress.Completed);
        Assert.Equal(1, tick.FlushCount);
    }

    [Fact]
    public async Task Incomplete_tick_flush_marks_the_runtime_unhealthy()
    {
        var tick = new RecordingTickHost([]) { FlushResult = false };
        var metrics = new CryBits.Server.Observability.ServerMetrics();

        var runtime = new ServerRuntime(
            new FakeTransportFactory(),
            new FakeSessionManager(),
            new RecordingWorldRuntime(),
            new RecordingSnapshotService(),
            new RecordingPersistenceWorker(),
            new FakeAdminService(),
            metrics,
            Array.Empty<CryBits.Server.Content.IContentAgent>(),
            Microsoft.Extensions.Options.Options.Create(ValidOptions()),
            NullLogger<ServerRuntime>.Instance,
            tick: tick);

        await runtime.StartAsync(TestContext.Current.CancellationToken);
        await runtime.StopAsync(TestContext.Current.CancellationToken);

        Assert.False(runtime.Status.IsRunning);
        Assert.Equal(1, runtime.Status.PersistenceFailures);
        Assert.Equal(1, metrics.PersistenceFailureCount);
    }

    [Fact]
    public async Task Stop_is_idempotent()
    {
        var order = new List<string>();
        var runtime = new ServerRuntime(
            new FakeTransportFactory(order),
            new FakeSessionManager(order),
            new RecordingWorldRuntime(order),
            new RecordingSnapshotService(order),
            new RecordingPersistenceWorker(order),
            new FakeAdminService(),
            new CryBits.Server.Observability.ServerMetrics(),
            Array.Empty<CryBits.Server.Content.IContentAgent>(),
            Microsoft.Extensions.Options.Options.Create(ValidOptions()),
            NullLogger<ServerRuntime>.Instance);

        await runtime.StartAsync(TestContext.Current.CancellationToken);
        await runtime.StopAsync(TestContext.Current.CancellationToken);
        await runtime.StopAsync(TestContext.Current.CancellationToken);

        Assert.Single(order, step => step == "transport");
        Assert.Single(order, step => step == "persistence");
    }

    [Fact]
    public async Task Restarting_a_stopped_runtime_is_refused()
    {
        var order = new List<string>();
        var runtime = new ServerRuntime(
            new FakeTransportFactory(order),
            new FakeSessionManager(order),
            new RecordingWorldRuntime(order),
            new RecordingSnapshotService(order),
            new RecordingPersistenceWorker(order),
            new FakeAdminService(),
            new CryBits.Server.Observability.ServerMetrics(),
            Array.Empty<CryBits.Server.Content.IContentAgent>(),
            Microsoft.Extensions.Options.Options.Create(ValidOptions()),
            NullLogger<ServerRuntime>.Instance);

        await runtime.StartAsync(TestContext.Current.CancellationToken);
        await runtime.StopAsync(TestContext.Current.CancellationToken);

        // The persistence boundary is sealed and the zones were released, so a second start would run a
        // graph that can never save or simulate. The runtime refuses instead of reporting a healthy shell.
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => runtime.StartAsync(TestContext.Current.CancellationToken));

        Assert.Contains("single-use", error.Message, StringComparison.Ordinal);
        Assert.Single(order, step => step == "transport");
    }

    private static ServerOptions ValidOptions() => new()
    {
        ConnectionString = "Data Source=:memory:",
        Persistence = new ServerPersistenceOptions { Provider = ServerPersistenceProvider.Sqlite },
    };
}

/// <summary>Verifies host health, metrics, content-agent registration, and startup cleanup.</summary>
public sealed class ServerHostTests
{
    [Fact]
    public async Task Registered_content_agent_is_resolved_and_started()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [$"{ServerOptions.SectionName}:ConnectionString"] = "Data Source=:memory:",
                    [$"{ServerOptions.SectionName}:Persistence:Provider"] = "Sqlite",
                })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<CryBits.Server.Composition.IServerTransportFactory>(new FakeTransportFactory());
        services.AddSingleton<ISessionManager>(new FakeSessionManager());
        services.AddSingleton<IWorldRuntime>(new RecordingWorldRuntime());
        services.AddSingleton<ISnapshotService>(new RecordingSnapshotService());
        services.AddSingleton<ICharacterPersistenceWorker>(new RecordingPersistenceWorker());
        services.AddCryBitsServer(configuration);
        services.AddContentAgent<FakeContentAgent>();
        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(CryBits.Server.Content.IContentAgent));
        await using var provider = services.BuildServiceProvider();
        Assert.NotEmpty(provider.GetServices<CryBits.Server.Content.IContentAgent>());

        var runtime = provider.GetRequiredService<ServerRuntime>();
        var agent = Assert.IsType<FakeContentAgent>(runtime.ContentAgent);
        await runtime.StartAsync(TestContext.Current.CancellationToken);
        Assert.Equal(["start"], agent.Calls);
        await runtime.StopAsync(TestContext.Current.CancellationToken);
        Assert.Equal(["start", "stop"], agent.Calls);
    }

    [Fact]
    public async Task Failed_flush_marks_the_runtime_unhealthy_and_counts_the_failure()
    {
        var persistence = new RecordingPersistenceWorker { FlushResult = false };
        var metrics = new CryBits.Server.Observability.ServerMetrics();
        var runtime = new ServerRuntime(
            new FakeTransportFactory(),
            new FakeSessionManager(),
            new RecordingWorldRuntime(),
            new RecordingSnapshotService(),
            persistence,
            new FakeAdminService(),
            metrics,
            Array.Empty<CryBits.Server.Content.IContentAgent>(),
            Microsoft.Extensions.Options.Options.Create(ValidOptions()),
            NullLogger<ServerRuntime>.Instance);

        await runtime.StartAsync(TestContext.Current.CancellationToken);
        await runtime.StopAsync(TestContext.Current.CancellationToken);

        var status = runtime.Status;
        Assert.False(status.IsRunning);
        Assert.Equal(1, status.PersistenceFailures);
        Assert.Equal(1, status.FailedCharacters);
        Assert.Equal(1, metrics.PersistenceFailureCount);
    }

    [Fact]
    public async Task Flush_exception_marks_the_runtime_unhealthy_and_counts_the_failure()
    {
        var persistence = new RecordingPersistenceWorker { ThrowOnFlush = true };
        var metrics = new CryBits.Server.Observability.ServerMetrics();
        var runtime = new ServerRuntime(
            new FakeTransportFactory(),
            new FakeSessionManager(),
            new RecordingWorldRuntime(),
            new RecordingSnapshotService(),
            persistence,
            new FakeAdminService(),
            metrics,
            Array.Empty<CryBits.Server.Content.IContentAgent>(),
            Microsoft.Extensions.Options.Options.Create(ValidOptions()),
            NullLogger<ServerRuntime>.Instance);

        await runtime.StartAsync(TestContext.Current.CancellationToken);
        await runtime.StopAsync(TestContext.Current.CancellationToken);

        Assert.False(runtime.Status.IsRunning);
        Assert.Equal(1, runtime.Status.PersistenceFailures);
        Assert.Equal(1, metrics.PersistenceFailureCount);
    }

    [Fact]
    public async Task Startup_bind_failure_stops_the_content_agent_and_cancels_the_worker()
    {
        var agent = new FakeContentAgent();
        var runtime = new ServerRuntime(
            new ThrowingTransportFactory(),
            new FakeSessionManager(),
            new RecordingWorldRuntime(),
            new RecordingSnapshotService(),
            new RecordingPersistenceWorker(),
            new FakeAdminService(),
            new CryBits.Server.Observability.ServerMetrics(),
            [agent],
            Microsoft.Extensions.Options.Options.Create(ValidOptions()),
            NullLogger<ServerRuntime>.Instance);

        await Assert.ThrowsAsync<TransportException>(
            () => runtime.StartAsync(TestContext.Current.CancellationToken));

        Assert.Equal(["start", "stop"], agent.Calls);
        Assert.False(runtime.Status.IsRunning);
        await runtime.DisposeAsync();
    }

    [Fact]
    public async Task Explicit_migration_makes_the_schema_verifiable()
    {
        var path = Path.Combine(Path.GetTempPath(), "crybits-w7a-" + Guid.CreateVersion7().ToString("N") + ".db");
        var options = new ServerOptions
        {
            ConnectionString = "Data Source=" + path,
            Persistence = new ServerPersistenceOptions { Provider = ServerPersistenceProvider.Sqlite },
        };

        try
        {
            await PersistenceBootstrapper.ApplyMigrationsAsync(options, TestContext.Current.CancellationToken);
            var verified = await PersistenceBootstrapper.VerifyAsync(options, TestContext.Current.CancellationToken);

            Assert.True(verified.IsSuccess, verified.IsFailure ? verified.Error.Code : string.Empty);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Health_policy_reports_unhealthy_when_not_accepting()
    {
        var status = new ServerRuntimeStatus(
            IsRunning: true,
            IsStopping: false,
            ActiveSessions: 0,
            ContentReady: true,
            SavedCharacters: 0,
            FailedCharacters: 0,
            ProtocolErrors: 0,
            PersistenceFailures: 0,
            FaultedSessions: 0,
            Accepting: false);

        var verdict = ServerHealthPolicy.Evaluate(status);

        Assert.Equal(ServerHealth.Unhealthy, verdict.Status);
    }

    [Fact]
    public void Metrics_text_exposes_protocol_and_persistence_counters()
    {
        var status = new ServerRuntimeStatus(
            IsRunning: true,
            IsStopping: false,
            ActiveSessions: 3,
            ContentReady: true,
            SavedCharacters: 4,
            FailedCharacters: 1,
            ProtocolErrors: 2,
            PersistenceFailures: 5,
            FaultedSessions: 1,
            Accepting: true);

        var text = ServerMetricsText.Render(status);

        Assert.Contains("crybits_server_sessions_active 3", text, StringComparison.Ordinal);
        Assert.Contains("crybits_server_protocol_errors 2", text, StringComparison.Ordinal);
        Assert.Contains("crybits_server_persistence_failures 5", text, StringComparison.Ordinal);
        Assert.Contains("crybits_server_sessions_faulted 1", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Health_policy_degrades_when_sessions_faulted()
    {
        var status = new ServerRuntimeStatus(
            IsRunning: true,
            IsStopping: false,
            ActiveSessions: 1,
            ContentReady: true,
            SavedCharacters: 0,
            FailedCharacters: 0,
            ProtocolErrors: 0,
            PersistenceFailures: 0,
            FaultedSessions: 1,
            Accepting: true);

        var verdict = ServerHealthPolicy.Evaluate(status);

        Assert.Equal(ServerHealth.Degraded, verdict.Status);
    }

    private static ServerOptions ValidOptions() => new()
    {
        ConnectionString = "Data Source=:memory:",
        Persistence = new ServerPersistenceOptions { Provider = ServerPersistenceProvider.Sqlite },
    };
}

internal sealed class ThrowingTransportFactory : CryBits.Server.Composition.IServerTransportFactory
{
    public ValueTask<ITransportListener> CreateAsync(CancellationToken cancellationToken) =>
        throw TransportException.Closed(TransportCloseReason.Normal);
}
