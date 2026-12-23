namespace CryBits.Server.Options;

/// <summary>
/// Optional observability export settings.
/// </summary>
/// <remarks>
/// Export is off by default: when <see cref="Enabled"/> is <see langword="false"/> no optional
/// <see cref="System.Diagnostics.ActivitySource"/> or <see cref="System.Diagnostics.Metrics.Meter"/> is
/// created by <see cref="CryBits.Server.Observability.ServerTelemetry"/> and no admin or lifecycle activity/counter is
/// recorded. The server's existing <see cref="CryBits.Server.Observability.ServerMetrics"/> diagnostics and the
/// <c>/metrics</c> scrape endpoint remain always on and are not controlled by this switch. Turning it on
/// enables the engine's OpenTelemetry-compatible <see cref="System.Diagnostics.ActivitySource"/> and
/// <see cref="System.Diagnostics.Metrics.Meter"/>; a deployment attaches its own OpenTelemetry exporter
/// (OTLP, console, collector) to those names.
/// </remarks>
public sealed record ServerTelemetryOptions
{
    /// <summary>Whether the engine's telemetry activity source and meter are active.</summary>
    public bool Enabled { get; init; }
}
