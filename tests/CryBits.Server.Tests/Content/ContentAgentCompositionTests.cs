using CryBits.Content.Catalogs;
using CryBits.Content.Rules;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Server.Composition;
using CryBits.Server.Content;
using CryBits.Server.Observability;
using CryBits.Server.Options;
using CryBits.Server.Tests;
using CryBits.Server.World;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CryBits.Server.Tests.LiveContent;

/// <summary>
/// Composition coverage for the live content agent: resolution, the real decode path, explicit
/// replacement, disposal, and the runtime status surface.
/// </summary>
public sealed class ContentAgentCompositionTests
{
    /// <summary>The composed graph resolves one live agent and disposes it with the provider.</summary>
    [Fact]
    public async Task Composition_resolves_the_live_agent_and_disposes_it()
    {
        var source = new FakeLiveContentSource();
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionA);

        var services = BuildServices(source, decoder: new FakeBundleDecoder());
        await using var provider = services.BuildServiceProvider();

        var agent = Assert.IsType<ContentAgent>(provider.GetRequiredService<IContentAgent>());
        Assert.Same(agent, provider.GetRequiredService<ContentAgent>());
        Assert.Single(provider.GetServices<IContentAgent>());
        Assert.NotNull(provider.GetRequiredService<ContentAgentMetrics>());

        var options = provider.GetRequiredService<ContentAgentOptions>();
        Assert.Equal("http://localhost:5180", options.Endpoint);
        Assert.Equal("test-token", options.Token);

        await agent.StartAsync(TestContext.Current.CancellationToken);
        Assert.True(agent.IsReady);
        Assert.Equal(
            ContentAgentTestKit.RevisionA,
            provider.GetRequiredService<ContentReadinessState>().ContentRevision);
    }

    /// <summary>A composed agent disposes its background work with the provider.</summary>
    [Fact]
    public async Task Provider_disposal_stops_the_composed_agent()
    {
        var source = new FakeLiveContentSource();
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionA);

        var services = BuildServices(source, decoder: new FakeBundleDecoder());
        var provider = services.BuildServiceProvider();
        var agent = Assert.IsType<ContentAgent>(provider.GetRequiredService<IContentAgent>());
        await agent.StartAsync(TestContext.Current.CancellationToken);
        Assert.True(agent.IsActive);
        var downloads = source.DownloadCalls;

        await provider.DisposeAsync();

        Assert.False(agent.IsActive);
        // Disposal awaited the background tasks; a queued change must not trigger a fetch.
        source.Push(new LiveContentChange(ContentAgentTestKit.RevisionB, AffectsLive: true));
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.Equal(downloads, source.DownloadCalls);
    }

    /// <summary>Composition binds the runtime reader and the content-service source.</summary>
    [Fact]
    public void Composition_binds_the_runtime_bundle_decoder_and_live_source()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCryBitsServer(ContentConfiguration());
        using var provider = services.BuildServiceProvider();

        Assert.IsType<ContentBundleDecoder>(provider.GetRequiredService<IContentBundleDecoder>());
        Assert.IsType<ContentServiceLiveSource>(provider.GetRequiredService<ILiveContentSource>());
    }

    /// <summary>The composed graph activates a fixture compiled by the real content compiler.</summary>
    [Fact]
    public async Task Composition_activates_a_real_compiled_bundle()
    {
        using var fixture = CompiledContentFixture.Create();
        var (bytes, schemaHash) = fixture.Compile();
        var source = new FakeLiveContentSource();
        source.SetLive(
            new LiveContentDescriptor(CompiledContentFixture.Revision, ContentHash.From(bytes)),
            bytes);

        var services = BuildServices(source, decoder: null);
        await using var provider = services.BuildServiceProvider();
        var agent = Assert.IsType<ContentAgent>(provider.GetRequiredService<IContentAgent>());
        var readiness = provider.GetRequiredService<ContentReadinessState>();

        await agent.StartAsync(TestContext.Current.CancellationToken);

        Assert.True(agent.IsReady);
        Assert.Equal(CompiledContentFixture.Revision, readiness.ContentRevision);
        var snapshot = Assert.IsType<ContentSnapshot>(readiness.Snapshot);
        Assert.Equal(CompiledContentFixture.Revision, snapshot.Revision);
        Assert.Equal(ContentSchemaVersion.Current, snapshot.SchemaVersion);
        Assert.Equal(ContentSchemaIdentity.Compute(ContentSchemaVersion.Current), schemaHash);
        Assert.Equal(GameRules.Default, snapshot.Rules);
        Assert.Empty(snapshot.Definitions.Classes.Items);
        Assert.Equal(0, snapshot.Maps.Count);
        Assert.Equal(1, agent.Health.ActivationCount);
        Assert.False(agent.Health.IsDegraded);
    }

    /// <summary>A bundle compiled for another schema is rejected before publication.</summary>
    [Fact]
    public async Task Schema_incompatible_bundle_is_rejected_before_publish()
    {
        using var fixture = CompiledContentFixture.Create();
        var (bytes, _) = fixture.Compile();
        var source = new FakeLiveContentSource();
        source.SetLive(
            new LiveContentDescriptor(CompiledContentFixture.Revision, ContentHash.From(bytes)),
            bytes);

        var readiness = new ContentReadinessState();
        var agent = new ContentAgent(
            readiness,
            source,
            new ContentBundleDecoder(),
            new ContentAgentOptions
            {
                Endpoint = "http://localhost:5180",
                Token = "test-token",
                SchemaVersion = new ContentSchemaVersion(2),
                PollIntervalMilliseconds = 20,
                InitialBackoffMilliseconds = 1,
                MaxBackoffMilliseconds = 5,
                WatchRetryMilliseconds = 5,
            },
            NullLogger<ContentAgent>.Instance);

        await agent.StartAsync(TestContext.Current.CancellationToken);
        await ContentAgentTestKit.WaitUntilAsync(() => agent.Health.FailureCount > 0);

        Assert.False(agent.IsReady);
        Assert.Null(readiness.Snapshot);
        Assert.Equal(ContentAgentFailureCode.DecodeFailed, agent.Health.LastFailure!.Value.Code);

        await agent.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>An explicitly registered agent replaces the composed one.</summary>
    [Fact]
    public void Explicit_registration_before_composition_replaces_the_agent()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddContentAgent<FakeContentAgent>();
        services.AddCryBitsServer(ContentConfiguration());

        using var provider = services.BuildServiceProvider();
        Assert.Single(provider.GetServices<IContentAgent>());
        Assert.IsType<FakeContentAgent>(provider.GetRequiredService<IContentAgent>());
    }

    /// <summary>An explicit registration after composition replaces the composed agent too.</summary>
    [Fact]
    public void Explicit_registration_after_composition_replaces_the_agent()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCryBitsServer(ContentConfiguration());
        services.AddContentAgent<FakeContentAgent>();

        using var provider = services.BuildServiceProvider();
        Assert.Single(provider.GetServices<IContentAgent>());
        Assert.IsType<FakeContentAgent>(provider.GetRequiredService<IContentAgent>());
    }

    /// <summary>A host without a configured endpoint composes no content agent at all.</summary>
    [Fact]
    public void Composition_without_an_endpoint_registers_no_agent()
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
                    })
                .Build());

        using var provider = services.BuildServiceProvider();
        Assert.Empty(provider.GetServices<IContentAgent>());
        Assert.Null(provider.GetService<ILiveContentSource>());
    }

    /// <summary>The runtime status reports the revision the agent published.</summary>
    [Fact]
    public async Task Runtime_status_reports_the_published_revision()
    {
        var agent = ContentAgentTestKit.Create(out var readiness, out var source, out _);
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionA);

        await using var runtime = BuildRuntime(agent, readiness);
        await runtime.StartAsync(TestContext.Current.CancellationToken);

        var status = runtime.Status;
        Assert.Equal(ContentAgentTestKit.RevisionA, status.ContentRevision);
        Assert.True(status.ContentReady);
        Assert.False(status.ContentDegraded);
        Assert.Equal(0, status.ContentActivationFailures);

        await runtime.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>The runtime status reports content degradation and the failure count.</summary>
    [Fact]
    public async Task Runtime_status_reports_content_degradation()
    {
        var agent = ContentAgentTestKit.Create(out var readiness, out var source, out _);

        // The service reports a live revision whose bundle cannot match the recorded digest, so the
        // first activation fails and the agent degrades while staying not-ready.
        var (bytes, _) = ContentAgentTestKit.Bundle(11);
        var (_, recordedHash) = ContentAgentTestKit.Bundle(12);
        source.SetLive(new LiveContentDescriptor(ContentAgentTestKit.RevisionA, recordedHash), bytes);

        await using var runtime = BuildRuntime(agent, readiness);
        await runtime.StartAsync(TestContext.Current.CancellationToken);

        var status = runtime.Status;
        Assert.False(status.ContentReady);
        Assert.True(status.ContentDegraded);
        Assert.True(status.ContentActivationFailures >= 1);
        Assert.Equal(ContentRevision.Empty, status.ContentRevision);

        await runtime.StopAsync(TestContext.Current.CancellationToken);
        Assert.False(agent.IsActive);
    }

    private static ServiceCollection BuildServices(
        FakeLiveContentSource source,
        IContentBundleDecoder? decoder)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ILiveContentSource>(source);
        if (decoder is not null)
        {
            services.AddSingleton(decoder);
        }

        services.AddCryBitsServer(ContentConfiguration());
        return services;
    }

    private static IConfiguration ContentConfiguration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [$"{ServerOptions.SectionName}:ConnectionString"] = "Data Source=:memory:",
                    [$"{ServerOptions.SectionName}:Persistence:Provider"] = "Sqlite",
                    [$"{ServerOptions.SectionName}:ContentServiceEndpoint"] = "http://localhost:5180",
                    [$"{ContentAgentOptions.SectionName}:Token"] = "test-token",
                    [$"{ContentAgentOptions.SectionName}:PollIntervalMilliseconds"] = "20",
                })
            .Build();

    private static ServerRuntime BuildRuntime(ContentAgent agent, ContentReadinessState readiness) =>
        new(
            new FakeTransportFactory(),
            new FakeSessionManager(),
            new ReadinessWorldRuntime(readiness),
            new RecordingSnapshotService(),
            new RecordingPersistenceWorker(),
            new FakeAdminService(),
            new ServerMetrics(),
            [agent],
            Microsoft.Extensions.Options.Options.Create(new ServerOptions()),
            NullLogger<ServerRuntime>.Instance);

    /// <summary>A world runtime whose content state is the readiness the agent publishes into.</summary>
    private sealed class ReadinessWorldRuntime : IWorldRuntime
    {
        private readonly ContentReadinessState _readiness;

        internal ReadinessWorldRuntime(ContentReadinessState readiness) => _readiness = readiness;

        public bool IsContentReady => _readiness.IsContentReady;

        public ContentRevision ContentRevision => _readiness.ContentRevision;

        public ZoneState? FindZone(ZoneId zone) => null;

        public ZoneState CreateZone(ZoneId zone, ulong worldSeed = 0) =>
            throw new NotSupportedException("The readiness fake simulates no zone.");

        public ZoneState AdoptZone(ZoneState zone) => zone;

        public bool IsZoneReady(ZoneId zone) => IsContentReady;

        public ValueTask StopAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }
}
