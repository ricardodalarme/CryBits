using CryBits.Server.Admin;
using CryBits.Server.Auth;
using CryBits.Server.Characters;
using CryBits.Server.Composition;
using CryBits.Server.Options;
using CryBits.Server.Persistence;
using CryBits.Server.Sessions;
using CryBits.Server.Snapshots;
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
        Assert.InRange(provider.GetRequiredService<IOptions<ServerOptions>>().Value.MaxSessions, 1, int.MaxValue);
        Assert.Null(provider.GetRequiredService<ServerRuntime>().ContentAgent);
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
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [$"{ServerOptions.SectionName}:ConnectionString"] = "Data Source=:memory:",
                    [$"{ServerOptions.SectionName}:MaxSessions"] = maxSessions.ToString(),
                    [$"{ServerOptions.SectionName}:Persistence:Provider"] = "Sqlite",
                    [$"{ServerOptions.SectionName}:Quic:ListenPort"] = "0",
                })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCryBitsServer(configuration);
        return services.BuildServiceProvider();
    }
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
            new FakeServiceProvider(),
            Microsoft.Extensions.Options.Options.Create(ValidOptions()),
            NullLogger<ServerRuntime>.Instance);

        await runtime.StartAsync(TestContext.Current.CancellationToken);
        await runtime.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(
            ["accepting", "ingress", "snapshots", "zones", "transport", "persistence"],
            order);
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
            new FakeServiceProvider(),
            Microsoft.Extensions.Options.Options.Create(ValidOptions()),
            NullLogger<ServerRuntime>.Instance);

        await runtime.StartAsync(TestContext.Current.CancellationToken);
        await runtime.StopAsync(TestContext.Current.CancellationToken);
        await runtime.StopAsync(TestContext.Current.CancellationToken);

        Assert.Single(order, step => step == "transport");
        Assert.Single(order, step => step == "persistence");
    }

    private static ServerOptions ValidOptions() => new()
    {
        ConnectionString = "Data Source=:memory:",
        Persistence = new ServerPersistenceOptions { Provider = ServerPersistenceProvider.Sqlite },
    };
}
