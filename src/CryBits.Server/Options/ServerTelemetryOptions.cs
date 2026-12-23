namespace CryBits.Server.Options;

/// <summary>
/// Optional observability export settings.
/// </summary>
/// <remarks>
/// Export is off by default: when <see cref="Enabled"/> is <see langword="false"/> no activity source or
/// meter is created and no trace or metric is recorded. Turning it on enables the engine's
/// OpenTelemetry-compatible <see cref="System.Diagnostics.ActivitySource"/> and
/// <see cref="System.Diagnostics.Metrics.Meter"/>; a deployment attaches its own OpenTelemetry exporter
/// (OTLP, console, collector) to those names.
/// </remarks>
public sealed record ServerTelemetryOptions
{
    /// <summary>Whether the engine's telemetry activity source and meter are active.</summary>
    public bool Enabled { get; init; }
}
