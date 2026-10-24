using CryBits.Server.Composition;
using CryBits.Server.Content;
using CryBits.Server.Observability;
using CryBits.Server.Options;
using CryBits.Server.Tests;
using CryBits.Server.World;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CryBits.Server.Tests.LiveContent;

/// <summary>
/// Composition coverage for the live content agent: resolution, explicit replacement, disposal, and the
/// runtime status surface.
/// </summary>
public sealed class ContentAgentCompositionTests
{
    /// <summary>The composed graph resolves one live agent and disposes it with the provider.</summary>
    [Fact]
    public async Task Composition_resolves_the_live_agent_and_disposes_it()
    {
        var source = new FakeLiveContentSource();
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionA);

        var configuration = new ConfigurationBuilder()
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

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ILiveContentSource>(source);
        services.AddSingleton<IContentBundleDecoder>(new FakeBundleDecoder());
        services.AddCryBitsServer(configuration);

        var provider = services.BuildServiceProvider();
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

        await provider.DisposeAsync();
        Assert.False(agent.IsActive);
    }

    /// <summary>The composition binds the runtime reader and the content-service source.</summary>
    [Fact]
    public void Composition_binds_the_runtime_bundle_decoder_and_live_source()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [$"{ServerOptions.SectionName}:ConnectionString"] = "Data Source=:memory:",
                    [$"{ServerOptions.SectionName}:Persistence:Provider"] = "Sqlite",
                    [$"{ServerOptions.SectionName}:ContentServiceEndpoint"] = "http://localhost:5180",
                    [$"{ContentAgentOptions.SectionName}:Token"] = "test-token",
                })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCryBitsServer(configuration);

        using var provider = services.BuildServiceProvider();
        Assert.IsType<ContentBundleDecoder>(provider.GetRequiredService<IContentBundleDecoder>());
        Assert.IsType<ContentServiceLiveSource>(provider.GetRequiredService<ILiveContentSource>());
    }

    /// <summary>An explicitly registered agent replaces the composed one.</summary>
    [Fact]
    public void Explicit_registration_replaces_the_composed_agent()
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
        services.AddCryBitsServer(configuration);
        services.AddContentAgent<FakeContentAgent>();

        using var provider = services.BuildServiceProvider();
        Assert.Single(provider.GetServices<IContentAgent>());
        Assert.IsType<FakeContentAgent>(provider.GetRequiredService<IContentAgent>());
    }

    /// <summary>The runtime status reports the content revision, degradation, and failure count.</summary>
    [Fact]
    public async Task Runtime_status_reports_content_degradation()
    {
        var agent = ContentAgentTestKit.Create(out _, out var source, out _, out _);

        // The service reports a live revision whose bundle cannot match the recorded digest, so the
        // first activation fails and the agent is degraded while staying not-ready.
        var (bytes, _) = ContentAgentTestKit.Bundle(11);
        var (_, recordedHash) = ContentAgentTestKit.Bundle(12);
        source.Live = new LiveContentDescriptor(ContentAgentTestKit.RevisionA, recordedHash);
        source.Bundle = bytes;

        await using var runtime = new ServerRuntime(
            new FakeTransportFactory(),
            new FakeSessionManager(),
            new RecordingWorldRuntime(),
            new RecordingSnapshotService(),
            new RecordingPersistenceWorker(),
            new FakeAdminService(),
            new ServerMetrics(),
            [agent],
            Microsoft.Extensions.Options.Options.Create(new ServerOptions()),
            NullLogger<ServerRuntime>.Instance);

        await runtime.StartAsync(TestContext.Current.CancellationToken);

        var status = runtime.Status;
        Assert.True(status.ContentDegraded);
        Assert.True(status.ContentActivationFailures >= 1);
        Assert.False(status.ContentRevision.IsEmpty);

        await runtime.StopAsync(TestContext.Current.CancellationToken);
        Assert.False(agent.IsActive);
    }

    /// <summary>A host without a configured endpoint composes no content agent at all.</summary>
    [Fact]
    public void Composition_without_an_endpoint_registers_no_agent()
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
        services.AddCryBitsServer(configuration);

        using var provider = services.BuildServiceProvider();
        Assert.Empty(provider.GetServices<IContentAgent>());
        Assert.Null(provider.GetService<ILiveContentSource>());
    }
}
