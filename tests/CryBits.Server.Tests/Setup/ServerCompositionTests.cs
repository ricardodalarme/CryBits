using CryBits.Networking.Abstractions;
using CryBits.Networking.Messages;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Server.Accounts.Characters;
using CryBits.Server.Accounts.Login;
using CryBits.Server.Admin;
using CryBits.Server.Admin.Commands;
using CryBits.Server.Metrics;
using CryBits.Server.Options;
using CryBits.Server.Replication;
using CryBits.Server.Replication.Interest;
using CryBits.Server.Replication.Snapshots;
using CryBits.Server.Saving;
using CryBits.Server.Sessions;
using CryBits.Server.Sessions.Commands;
using CryBits.Server.Setup;
using CryBits.Server.Ticking;
using CryBits.Server.Zones;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CryBits.Server.Tests.Setup;

/// <summary>Verifies the composition root resolves the full graph with no ambient state.</summary>
public sealed class ServerCompositionTests
{
    [Fact]
    public async Task Container_validates_on_build_with_scopes_and_resolves_the_full_graph()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCryBitsServer(BuildConfiguration());

        await using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true }
        );

        Assert.NotNull(provider.GetRequiredService<ServerRuntime>());
        Assert.NotNull(provider.GetRequiredService<IAdminService>());
        Assert.NotNull(provider.GetRequiredService<TickLoop>());
        Assert.NotNull(provider.GetRequiredService<IServerLoginEndpoint>());
        Assert.NotNull(provider.GetRequiredService<ISessionActorFactory>());
        Assert.NotEmpty(provider.GetServices<AdminCommandHandler>());
    }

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
    }

    [Fact]
    public async Task The_tick_and_the_decoder_share_one_interest_manager()
    {
        await using var provider = BuildProvider();

        var host = provider.GetRequiredService<TickLoop>();
        var manager = provider.GetRequiredService<InterestManager>();
        var decoder = Assert.IsType<GameplayCommandMessageDecoder>(
            provider.GetRequiredService<ICommandMessageDecoder>()
        );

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

        var host = provider.GetRequiredService<TickLoop>();

        // The Try* registration keeps composition idempotent.
        Assert.Same(host, Assert.Single(provider.GetServices<ITickHealth>()));
        Assert.Equal(host.FaultedTickCount, provider.GetRequiredService<ServerRuntime>().Status.TickFaults);
    }

    [Fact]
    public async Task Staff_commands_dispatch_to_admin_service_without_resolving_runtime()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCryBitsServer(BuildConfiguration());
        services.AddSingleton<IPersistenceStoreFactory>(
            new FakePersistenceStoreFactory(new FakeAccountRepository(), new FakeCharacterRepository())
        );

        await using var provider = services.BuildServiceProvider();

        _ = provider.GetRequiredService<IAdminService>();
        var staffCommands = provider.GetRequiredService<IStaffCommands>();

        var reply = await staffCommands.ExecuteAsync(
            new AdminCommandRequest(AdminActionKind.Announce, string.Empty, "Hello", Guid.Empty, 0, 0),
            HostAdminAuthorization.HostRequester,
            Guid.Empty,
            0,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(0, reply.ErrorCode);
    }

    [Fact]
    public async Task Two_containers_hold_independent_options()
    {
        await using var first = BuildProvider(maxSessions: 11);
        await using var second = BuildProvider(maxSessions: 22);

        Assert.Equal(11, first.GetRequiredService<IOptions<ServerOptions>>().Value.MaxSessions);
        Assert.Equal(22, second.GetRequiredService<IOptions<ServerOptions>>().Value.MaxSessions);
    }

    [Fact]
    public async Task Disposing_the_container_disposes_container_owned_singletons_once()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCryBitsServer(BuildConfiguration());
        var login = new CountingLoginEndpoint();
        services.AddSingleton<IServerLoginEndpoint>(_ => login);

        await using (var provider = services.BuildServiceProvider())
        {
            _ = provider.GetRequiredService<ServerRuntime>();
        }

        Assert.Equal(1, login.DisposeCount);
    }

    [Fact]
    public async Task Disposing_the_tick_loop_disposes_the_tick_recorder()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "crybits-recorder-dispose-" + Guid.CreateVersion7().ToString("N") + ".jsonl"
        );
        try
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddCryBitsServer(
                new ConfigurationBuilder()
                    .AddInMemoryCollection(
                        new Dictionary<string, string?>
                        {
                            [$"{ServerOptions.SectionName}:ConnectionString"] = "Data Source=:memory:",
                            [$"{ServerOptions.SectionName}:Persistence:Provider"] = "Sqlite",
                            [$"{ServerOptions.SectionName}:Network:ListenPort"] = "0",
                            [$"{ServerOptions.SectionName}:Development"] = "true",
                            [$"{ServerOptions.SectionName}:Record"] = path,
                        }
                    )
                    .Build()
            );

            await using (var provider = services.BuildServiceProvider())
            {
                _ = provider.GetRequiredService<TickLoop>();
            }

            // If TickRecorder leaked its StreamWriter, opening with FileShare.None would throw IOException.
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            Assert.True(stream.CanRead);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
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
                }
            )
            .Build();
}

/// <summary>Verifies the documented shutdown order.</summary>
public sealed class ServerRuntimeShutdownTests
{
    [Fact]
    public async Task Shutdown_runs_in_the_documented_order()
    {
        var order = new List<string>();
        using var metrics = new ServerMetrics();
        var runtime = new ServerRuntime(
            new FakeTransportFactory(order),
            new FakeSessionManager(order),
            new RecordingWorldRuntime(order),
            new RecordingPersistenceWorker(order),
            new FakeAdminService(),
            metrics,
            Microsoft.Extensions.Options.Options.Create(ValidOptions()),
            NullLogger<ServerRuntime>.Instance
        );

        await runtime.StartAsync(TestContext.Current.CancellationToken);
        await runtime.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["accepting", "ingress", "persistence", "zones", "transport"], order);
    }

    [Fact]
    public async Task Shutdown_stops_the_tick_and_releases_sessions_before_the_flush()
    {
        // ADR-055 and the W7-H contract: stop accepting, complete ingress, stop the tick, drain the
        // sessions and release their observers, then the persistence flush, the zones,
        // and finally the transport.
        var order = new List<string>();
        var tick = new RecordingTickHost(order);
        var ingress = new RecordingCommandIngress(order);
        var persistence = new RecordingPersistenceWorker(order);

        using var metrics = new ServerMetrics();
        var runtime = new ServerRuntime(
            new FakeTransportFactory(order),
            new FakeSessionManager(order),
            new RecordingWorldRuntime(order),
            persistence,
            new FakeAdminService(),
            metrics,
            Microsoft.Extensions.Options.Options.Create(ValidOptions()),
            NullLogger<ServerRuntime>.Instance,
            tick: tick,
            commandIngress: ingress
        );

        await runtime.StartAsync(TestContext.Current.CancellationToken);
        await runtime.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                "tick-start",
                "accepting",
                "ingress-complete",
                "tick-stop",
                "ingress",
                "tick-release",
                "persistence",
                "zones",
                "transport",
            ],
            order
        );

        Assert.True(tick.Released);
        Assert.True(ingress.Completed);
        Assert.Equal(1, tick.FlushCount);
    }

    [Fact]
    public async Task Incomplete_tick_flush_marks_the_runtime_unhealthy()
    {
        var tick = new RecordingTickHost([]) { FlushResult = false };
        using var metrics = new ServerMetrics();

        var runtime = new ServerRuntime(
            new FakeTransportFactory(),
            new FakeSessionManager(),
            new RecordingWorldRuntime(),
            new RecordingPersistenceWorker(),
            new FakeAdminService(),
            metrics,
            Microsoft.Extensions.Options.Options.Create(ValidOptions()),
            NullLogger<ServerRuntime>.Instance,
            tick: tick
        );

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
        using var metrics = new ServerMetrics();
        var runtime = new ServerRuntime(
            new FakeTransportFactory(order),
            new FakeSessionManager(order),
            new RecordingWorldRuntime(order),
            new RecordingPersistenceWorker(order),
            new FakeAdminService(),
            metrics,
            Microsoft.Extensions.Options.Options.Create(ValidOptions()),
            NullLogger<ServerRuntime>.Instance
        );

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
        using var metrics = new ServerMetrics();
        var runtime = new ServerRuntime(
            new FakeTransportFactory(order),
            new FakeSessionManager(order),
            new RecordingWorldRuntime(order),
            new RecordingPersistenceWorker(order),
            new FakeAdminService(),
            metrics,
            Microsoft.Extensions.Options.Options.Create(ValidOptions()),
            NullLogger<ServerRuntime>.Instance
        );

        await runtime.StartAsync(TestContext.Current.CancellationToken);
        await runtime.StopAsync(TestContext.Current.CancellationToken);

        // The persistence boundary is sealed and the zones were released, so a second start would run a
        // graph that can never save or simulate. The runtime refuses instead of reporting a healthy shell.
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            runtime.StartAsync(TestContext.Current.CancellationToken)
        );

        Assert.Contains("single-use", error.Message, StringComparison.Ordinal);
        Assert.Single(order, step => step == "transport");
    }

    private static ServerOptions ValidOptions() =>
        new()
        {
            ConnectionString = "Data Source=:memory:",
            Persistence = new ServerPersistenceOptions { Provider = PersistenceProvider.Sqlite },
        };
}

/// <summary>Verifies host health, metrics, content-agent registration, and startup cleanup.</summary>
public sealed class ServerHostTests
{
    [Fact]
    public async Task Failed_flush_marks_the_runtime_unhealthy_and_counts_the_failure()
    {
        var persistence = new RecordingPersistenceWorker { FlushResult = false };
        using var metrics = new ServerMetrics();
        var runtime = new ServerRuntime(
            new FakeTransportFactory(),
            new FakeSessionManager(),
            new RecordingWorldRuntime(),
            persistence,
            new FakeAdminService(),
            metrics,
            Microsoft.Extensions.Options.Options.Create(ValidOptions()),
            NullLogger<ServerRuntime>.Instance
        );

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
        using var metrics = new ServerMetrics();
        var runtime = new ServerRuntime(
            new FakeTransportFactory(),
            new FakeSessionManager(),
            new RecordingWorldRuntime(),
            persistence,
            new FakeAdminService(),
            metrics,
            Microsoft.Extensions.Options.Options.Create(ValidOptions()),
            NullLogger<ServerRuntime>.Instance
        );

        await runtime.StartAsync(TestContext.Current.CancellationToken);
        await runtime.StopAsync(TestContext.Current.CancellationToken);

        Assert.False(runtime.Status.IsRunning);
        Assert.Equal(1, runtime.Status.PersistenceFailures);
        Assert.Equal(1, metrics.PersistenceFailureCount);
    }

    [Fact]
    public async Task Startup_bind_failure_stops_the_started_graph()
    {
        using var metrics = new ServerMetrics();
        var runtime = new ServerRuntime(
            new ThrowingTransportFactory(),
            new FakeSessionManager(),
            new RecordingWorldRuntime(),
            new RecordingPersistenceWorker(),
            new FakeAdminService(),
            metrics,
            Microsoft.Extensions.Options.Options.Create(ValidOptions()),
            NullLogger<ServerRuntime>.Instance
        );

        await Assert.ThrowsAsync<TransportException>(() => runtime.StartAsync(TestContext.Current.CancellationToken));

        Assert.False(runtime.Status.IsRunning);
        await runtime.DisposeAsync();
    }

    [Fact]
    public async Task Explicit_migration_makes_the_schema_verifiable()
    {
        var path = Path.Combine(Path.GetTempPath(), "crybits-w7a-" + Guid.CreateVersion7().ToString("N") + ".db");
        var options = new ServerOptions
        {
            ConnectionString = "Data Source=" + path + ";Pooling=False",
            Persistence = new ServerPersistenceOptions { Provider = PersistenceProvider.Sqlite },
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
            Accepting: false
        );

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
            Accepting: true
        );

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
            Accepting: true
        );

        var verdict = ServerHealthPolicy.Evaluate(status);

        Assert.Equal(ServerHealth.Degraded, verdict.Status);
    }

    private static ServerOptions ValidOptions() =>
        new()
        {
            ConnectionString = "Data Source=:memory:",
            Persistence = new ServerPersistenceOptions { Provider = PersistenceProvider.Sqlite },
        };
}

internal sealed class ThrowingTransportFactory : IServerTransportFactory
{
    public ValueTask<ITransportListener> CreateAsync(CancellationToken cancellationToken) =>
        throw TransportException.Closed(TransportCloseReason.Normal);
}

internal sealed class CountingLoginEndpoint : IServerLoginEndpoint
{
    public int DisposeCount { get; private set; }

    public TransportAddress? LocalAddress => null;

    public string? Fingerprint => null;

    public ValueTask StartAsync(TransportAddress gameEndpoint, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public ValueTask DisposeAsync()
    {
        DisposeCount++;
        return ValueTask.CompletedTask;
    }
}
