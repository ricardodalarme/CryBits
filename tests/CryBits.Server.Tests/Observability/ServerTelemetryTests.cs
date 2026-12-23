using System.Diagnostics;
using System.Diagnostics.Metrics;
using CryBits.Networking.Abstractions;
using CryBits.Server.Admin;
using CryBits.Server.Observability;
using CryBits.Server.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Hosting;
using CryBits.Server.Composition;

namespace CryBits.Server.Tests.Observability;

/// <summary>Verifies optional OpenTelemetry-compatible traces and metrics are off by default and inert when off.</summary>
public sealed class ServerTelemetryTests
{
    [Fact]
    public void Telemetry_is_off_by_default_and_configuration_can_enable_it()
    {
        Assert.False(new ServerOptions().Telemetry.Enabled);

        using var provider = BuildProvider(
            new Dictionary<string, string?>
            {
                ["Server:Telemetry:Enabled"] = "false",
            });
        Assert.False(provider.GetRequiredService<IOptions<ServerOptions>>().Value.Telemetry.Enabled);

        using var enabled = BuildProvider(
            new Dictionary<string, string?>
            {
                ["Server:Telemetry:Enabled"] = "true",
            });
        Assert.True(enabled.GetRequiredService<IOptions<ServerOptions>>().Value.Telemetry.Enabled);
    }

    [Fact]
    public void Disabled_telemetry_creates_no_activity_or_measurement()
    {
        var activities = new List<Activity>();
        var measurements = new List<string>();
        using var activityListener = Listen(activities);
        using var meterListener = ListenMeter(_ => measurements.Add("metric"));
        using var telemetry = new ServerTelemetry(new ServerTelemetryOptions { Enabled = false });

        var activity = telemetry.StartAdminActivity("kick", "host");
        telemetry.RecordAdminCommand("kick", "succeeded", string.Empty, activity);
        telemetry.RecordRuntimeStarted();

        Assert.False(telemetry.Enabled);
        Assert.Null(activity);
        Assert.Empty(activities);
        Assert.Empty(measurements);
    }

    [Fact]
    public void Enabled_telemetry_emits_admin_activity_and_counter()
    {
        var activities = new List<Activity>();
        var measurements = new List<string>();
        using var activityListener = Listen(activities);
        using var meterListener = ListenMeter(instrument => measurements.Add(instrument.Name));
        using var telemetry = new ServerTelemetry(new ServerTelemetryOptions { Enabled = true });

        var activity = telemetry.StartAdminActivity("ban", "account:admin");
        telemetry.RecordAdminCommand("ban", "succeeded", string.Empty, activity);
        telemetry.RecordRuntimeStarted();
        activity?.Dispose();

        Assert.True(telemetry.Enabled);
        var recorded = Assert.Single(activities, item => item.OperationName == "admin.command");
        Assert.Equal("ban", recorded.GetTagItem("admin.command"));
        Assert.Equal("succeeded", recorded.GetTagItem("admin.outcome"));
        Assert.Contains("crybits.server.admin.commands", measurements);
        Assert.Contains("crybits.server.runtime.starts", measurements);
    }

    [Fact]
    public void Built_in_metrics_stay_on_when_optional_telemetry_is_disabled()
    {
        using var telemetry = new ServerTelemetry(new ServerTelemetryOptions { Enabled = false });
        using var metrics = new ServerMetrics();

        metrics.CommandsRejected(1);

        Assert.False(telemetry.Enabled);
        Assert.Equal(1, metrics.CommandsRejectedCount);
        Assert.NotEqual(ServerTelemetry.MeterName, ServerMetrics.MeterName);
    }

    [Fact]
    public async Task Admin_service_records_telemetry_only_when_enabled()
    {
        var ct = TestContext.Current.CancellationToken;
        var activities = new List<Activity>();
        using var activityListener = Listen(activities);
        using var meterListener = ListenMeter(_ => { });
        using var telemetry = new ServerTelemetry(new ServerTelemetryOptions { Enabled = true });
        var admin = new AdminService(
            new FakeSessionManager(),
            new RecordingWorldRuntime(),
            telemetry: telemetry);

        var result = await admin.ExecuteAsync(new AdminCommand("status", []), ct);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        Assert.Contains(activities, item => item.OperationName == "admin.command");
    }

    private static ServiceProvider BuildProvider(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Server:ConnectionString"] = "Data Source=:memory:",
                    ["Server:Persistence:Provider"] = "Sqlite",
                    ["Server:Network:ListenPort"] = "0",
                })
            .AddInMemoryCollection(settings)
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCryBitsServer(configuration);
        return services.BuildServiceProvider();
    }

    private static ActivityListener Listen(List<Activity> activities)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == ServerTelemetry.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStarted = activity =>
            {
                lock (activities)
                {
                    activities.Add(activity);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    private static MeterListener ListenMeter(Action<Instrument> published)
    {
        var listener = new MeterListener
        {
            InstrumentPublished = (instrument, meterListener) =>
            {
                if (instrument.Meter.Name == ServerTelemetry.MeterName)
                {
                    published(instrument);
                    meterListener.EnableMeasurementEvents(instrument);
                }
            },
        };
        listener.Start();
        return listener;
    }
}
