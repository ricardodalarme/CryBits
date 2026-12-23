using System.Diagnostics;
using System.Diagnostics.Metrics;
using CryBits.Server.Options;

namespace CryBits.Server.Observability;

/// <summary>
/// The engine's optional OpenTelemetry-compatible traces and metrics.
/// </summary>
/// <remarks>
/// <para>
/// Telemetry is inert when disabled: no <see cref="ActivitySource"/> and no <see cref="Meter"/> are created,
/// so a deployment that leaves <see cref="ServerTelemetryOptions.Enabled"/> off creates no optional
/// <c>CryBits.Server.Telemetry</c> instruments and records no admin or lifecycle activities/counters. The
/// built-in <see cref="Observability.ServerMetrics"/>, <c>TickMetrics</c> and <c>PersistenceMetrics</c>
/// recorders and the <c>/metrics</c> scrape endpoint are the always-on server diagnostics; they are separate
/// from this optional export layer. When enabled, the engine emits additional activities and counters on
/// the names below; an OpenTelemetry SDK in the host process can subscribe to them to export traces and
/// metrics.
/// </para>
/// <para>
/// No exporter package is referenced by the engine. The host configures export; the engine only emits
/// standard <see cref="System.Diagnostics"/> instrumentation.
/// </para>
/// </remarks>
public sealed class ServerTelemetry : IDisposable
{
    /// <summary>The activity source name operators subscribe to.</summary>
    public const string ActivitySourceName = "CryBits.Server";

    /// <summary>The meter name operators subscribe to.</summary>
    public const string MeterName = "CryBits.Server.Telemetry";

    private readonly ActivitySource? _activities;
    private readonly Meter? _meter;
    private readonly Counter<long>? _adminCommands;
    private readonly Counter<long>? _runtimeStarts;
    private int _disposed;

    /// <summary>Creates telemetry from the configured options.</summary>
    /// <param name="options">The telemetry settings.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public ServerTelemetry(ServerTelemetryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Enabled = options.Enabled;
        if (!Enabled)
        {
            return;
        }

        _activities = new ActivitySource(ActivitySourceName);
        _meter = new Meter(MeterName);
        _adminCommands = _meter.CreateCounter<long>("crybits.server.admin.commands");
        _runtimeStarts = _meter.CreateCounter<long>("crybits.server.runtime.starts");
    }

    /// <summary>Whether traces and metrics are active.</summary>
    public bool Enabled { get; }

    /// <summary>Starts one administrative command activity, or returns <see langword="null"/> when disabled.</summary>
    /// <param name="command">The command name.</param>
    /// <param name="requester">Who requested it.</param>
    /// <returns>The activity when enabled and listened to, otherwise <see langword="null"/>.</returns>
    public Activity? StartAdminActivity(string command, string requester)
    {
        if (!Enabled || _activities is null)
        {
            return null;
        }

        var activity = _activities.StartActivity("admin.command", ActivityKind.Internal);
        activity?.SetTag("admin.command", command);
        activity?.SetTag("admin.requester", requester);
        return activity;
    }

    /// <summary>Starts one server lifecycle activity, or returns <see langword="null"/> when disabled.</summary>
    /// <param name="operation">The lifecycle operation such as <c>start</c> or <c>stop</c>.</param>
    /// <returns>The activity when enabled and listened to, otherwise <see langword="null"/>.</returns>
    public Activity? StartRuntimeActivity(string operation)
    {
        if (!Enabled || _activities is null)
        {
            return null;
        }

        var activity = _activities.StartActivity("server." + operation, ActivityKind.Internal);
        activity?.SetTag("server.operation", operation);
        return activity;
    }

    /// <summary>Records the outcome of one administrative command.</summary>
    /// <param name="command">The command name.</param>
    /// <param name="outcome">The stable outcome label.</param>
    /// <param name="errorCode">The failure code, or empty on success.</param>
    /// <param name="activity">The command activity, or <see langword="null"/>.</param>
    public void RecordAdminCommand(string command, string outcome, string errorCode, Activity? activity)
    {
        if (!Enabled)
        {
            return;
        }

        activity?.SetTag("admin.outcome", outcome);
        if (!string.IsNullOrEmpty(errorCode))
        {
            activity?.SetTag("admin.error_code", errorCode);
        }

        _adminCommands?.Add(
            1,
            new KeyValuePair<string, object?>("command", command),
            new KeyValuePair<string, object?>("outcome", outcome));
    }

    /// <summary>Records one runtime start.</summary>
    public void RecordRuntimeStarted()
    {
        if (Enabled)
        {
            _runtimeStarts?.Add(1);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _activities?.Dispose();
            _meter?.Dispose();
        }
    }
}
