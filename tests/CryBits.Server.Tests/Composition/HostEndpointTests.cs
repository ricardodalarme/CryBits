using CryBits.Server.Composition;
using CryBits.Server.App;
using CryBits.Server.Sessions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;

namespace CryBits.Server.Tests.Composition;

/// <summary>Verifies the host's health and metrics HTTP endpoints.</summary>
public sealed class HostEndpointTests
{
    [Fact]
    public async Task Health_and_metrics_endpoints_respond_over_http()
    {
        var runtime = await BuildStartedRuntimeAsync();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRouting();
        builder.Services.AddHealthChecks().AddCheck<ServerHealthCheck>("server");
        builder.Services.AddSingleton(runtime);

        await using var app = builder.Build();
        ServerEndpoints.Map(app);
        await app.StartAsync(TestContext.Current.CancellationToken);

        try
        {
            var address = app.Services
                .GetRequiredService<IServer>()
                .Features
                .Get<IServerAddressesFeature>()!
                .Addresses
                .Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            using var healthResponse = await client.GetAsync(
                new Uri("/health", UriKind.Relative),
                TestContext.Current.CancellationToken);
            var healthBody = await healthResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

            Assert.Equal(System.Net.HttpStatusCode.OK, healthResponse.StatusCode);
            Assert.Contains("Healthy", healthBody, StringComparison.Ordinal);

            using var metricsResponse = await client.GetAsync(
                new Uri("/metrics", UriKind.Relative),
                TestContext.Current.CancellationToken);
            var metricsBody = await metricsResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

            Assert.Equal(System.Net.HttpStatusCode.OK, metricsResponse.StatusCode);
            Assert.Contains("crybits_server_sessions_active", metricsBody, StringComparison.Ordinal);
            Assert.Contains("crybits_server_protocol_errors", metricsBody, StringComparison.Ordinal);
        }
        finally
        {
            await app.StopAsync(TestContext.Current.CancellationToken);
            await runtime.DisposeAsync();
        }
    }

    [Fact]
    public async Task Health_reports_unhealthy_when_the_runtime_is_not_accepting()
    {
        var runtime = BuildStoppedRuntime();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRouting();
        builder.Services.AddHealthChecks().AddCheck<ServerHealthCheck>("server");
        builder.Services.AddSingleton(runtime);

        await using var app = builder.Build();
        ServerEndpoints.Map(app);
        await app.StartAsync(TestContext.Current.CancellationToken);

        try
        {
            var address = app.Services
                .GetRequiredService<IServer>()
                .Features
                .Get<IServerAddressesFeature>()!
                .Addresses
                .Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            using var response = await client.GetAsync(
                new Uri("/health", UriKind.Relative),
                TestContext.Current.CancellationToken);

            Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, response.StatusCode);
        }
        finally
        {
            await app.StopAsync(TestContext.Current.CancellationToken);
            await runtime.DisposeAsync();
        }
    }

    [Fact]
    public async Task Health_and_metrics_surface_faulted_sessions()
    {
        var runtime = await BuildStartedRuntimeAsync(faultedSessions: 1);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRouting();
        builder.Services.AddHealthChecks().AddCheck<ServerHealthCheck>("server");
        builder.Services.AddSingleton(runtime);

        await using var app = builder.Build();
        ServerEndpoints.Map(app);
        await app.StartAsync(TestContext.Current.CancellationToken);

        try
        {
            var address = app.Services
                .GetRequiredService<IServer>()
                .Features
                .Get<IServerAddressesFeature>()!
                .Addresses
                .Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            using var healthResponse = await client.GetAsync(
                new Uri("/health", UriKind.Relative),
                TestContext.Current.CancellationToken);
            var healthBody = await healthResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

            Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, healthResponse.StatusCode);
            Assert.Contains("Degraded", healthBody, StringComparison.Ordinal);

            using var metricsResponse = await client.GetAsync(
                new Uri("/metrics", UriKind.Relative),
                TestContext.Current.CancellationToken);
            var metricsBody = await metricsResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

            Assert.Contains("crybits_server_sessions_faulted 1", metricsBody, StringComparison.Ordinal);
        }
        finally
        {
            await app.StopAsync(TestContext.Current.CancellationToken);
            await runtime.DisposeAsync();
        }
    }


    [Fact]
    public async Task Live_ready_and_degraded_endpoints_report_clear_states()
    {
        var runtime = await BuildStartedRuntimeAsync();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRouting();
        builder.Services.AddHealthChecks().AddCheck<ServerHealthCheck>("server");
        builder.Services.AddSingleton(runtime);

        await using var app = builder.Build();
        ServerEndpoints.Map(app);
        await app.StartAsync(TestContext.Current.CancellationToken);

        try
        {
            var address = app.Services
                .GetRequiredService<IServer>()
                .Features
                .Get<IServerAddressesFeature>()!
                .Addresses
                .Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            using var live = await client.GetAsync(new Uri("/health/live", UriKind.Relative), TestContext.Current.CancellationToken);
            var liveBody = await live.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Equal(System.Net.HttpStatusCode.OK, live.StatusCode);
            Assert.Contains("\"running\":true", liveBody, StringComparison.Ordinal);

            using var ready = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), TestContext.Current.CancellationToken);
            var readyBody = await ready.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Equal(System.Net.HttpStatusCode.OK, ready.StatusCode);
            Assert.Contains("\"ready\":true", readyBody, StringComparison.Ordinal);

            using var degraded = await client.GetAsync(new Uri("/health/degraded", UriKind.Relative), TestContext.Current.CancellationToken);
            var degradedBody = await degraded.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Equal(System.Net.HttpStatusCode.OK, degraded.StatusCode);
            Assert.Contains("\"degraded\":false", degradedBody, StringComparison.Ordinal);
        }
        finally
        {
            await app.StopAsync(TestContext.Current.CancellationToken);
            await runtime.DisposeAsync();
        }
    }

    [Fact]
    public async Task Degraded_endpoint_reports_degraded_without_failing_liveness()
    {
        var runtime = await BuildStartedRuntimeAsync(faultedSessions: 1);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRouting();
        builder.Services.AddHealthChecks().AddCheck<ServerHealthCheck>("server");
        builder.Services.AddSingleton(runtime);

        await using var app = builder.Build();
        ServerEndpoints.Map(app);
        await app.StartAsync(TestContext.Current.CancellationToken);

        try
        {
            var address = app.Services
                .GetRequiredService<IServer>()
                .Features
                .Get<IServerAddressesFeature>()!
                .Addresses
                .Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            using var live = await client.GetAsync(new Uri("/health/live", UriKind.Relative), TestContext.Current.CancellationToken);
            Assert.Equal(System.Net.HttpStatusCode.OK, live.StatusCode);

            using var degraded = await client.GetAsync(new Uri("/health/degraded", UriKind.Relative), TestContext.Current.CancellationToken);
            var body = await degraded.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Equal(System.Net.HttpStatusCode.OK, degraded.StatusCode);
            Assert.Contains("\"degraded\":true", body, StringComparison.Ordinal);
            Assert.Contains("Degraded", body, StringComparison.Ordinal);
        }
        finally
        {
            await app.StopAsync(TestContext.Current.CancellationToken);
            await runtime.DisposeAsync();
        }
    }

    [Fact]
    public async Task Stopped_runtime_reports_not_live_and_not_ready()
    {
        var runtime = BuildStoppedRuntime();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRouting();
        builder.Services.AddHealthChecks().AddCheck<ServerHealthCheck>("server");
        builder.Services.AddSingleton(runtime);

        await using var app = builder.Build();
        ServerEndpoints.Map(app);
        await app.StartAsync(TestContext.Current.CancellationToken);

        try
        {
            var address = app.Services
                .GetRequiredService<IServer>()
                .Features
                .Get<IServerAddressesFeature>()!
                .Addresses
                .Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            using var live = await client.GetAsync(new Uri("/health/live", UriKind.Relative), TestContext.Current.CancellationToken);
            Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, live.StatusCode);

            using var ready = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), TestContext.Current.CancellationToken);
            Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, ready.StatusCode);
            var body = await ready.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Contains("\"ready\":false", body, StringComparison.Ordinal);
        }
        finally
        {
            await app.StopAsync(TestContext.Current.CancellationToken);
            await runtime.DisposeAsync();
        }
    }

    private static async Task<ServerRuntime> BuildStartedRuntimeAsync(int faultedSessions = 0)
    {
        var runtime = BuildStoppedRuntime(faultedSessions);
        await runtime.StartAsync(TestContext.Current.CancellationToken);
        return runtime;
    }

    private static ServerRuntime BuildStoppedRuntime(int faultedSessions = 0) =>
        new(
            new FakeTransportFactory(),
            new FakeSessionManager { FaultedSessions = faultedSessions },
            new RecordingWorldRuntime(),
            new RecordingSnapshotService(),
            new RecordingPersistenceWorker(),
            new FakeAdminService(),
            new CryBits.Server.Observability.ServerMetrics(),
            Microsoft.Extensions.Options.Options.Create(
                new CryBits.Server.Options.ServerOptions
                {
                    ConnectionString = "Data Source=:memory:",
                    Persistence = new CryBits.Server.Options.ServerPersistenceOptions
                    {
                        Provider = CryBits.Server.Options.ServerPersistenceProvider.Sqlite,
                    },
                }),
            NullLogger<ServerRuntime>.Instance);
}
