using System.Globalization;

namespace CryBits.Server.Composition;

/// <summary>
/// Renders the host's plain-text scrape payload from a runtime status snapshot.
/// </summary>
/// <remarks>
/// The endpoint exposes the cheap, already-aggregated gauges and counters the server owns. Full
/// <see cref="System.Diagnostics.Metrics.Meter"/> scraping remains W7-I; an operator subscribing to the
/// meter still receives the same values.
/// </remarks>
public static class ServerMetricsText
{
    /// <summary>Renders the Prometheus text exposition for a status snapshot.</summary>
    /// <param name="status">The runtime status.</param>
    /// <returns>A text payload with version 0.0.4 metadata.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="status"/> is <see langword="null"/>.</exception>
    public static string Render(ServerRuntimeStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);

        var invariant = CultureInfo.InvariantCulture;
        return string.Join(
            '\n',
            "# HELP crybits_server_running Whether the server graph is running.",
            "# TYPE crybits_server_running gauge",
            "crybits_server_running " + (status.IsRunning ? "1" : "0"),
            "# HELP crybits_server_sessions_active Accepted sessions.",
            "# TYPE crybits_server_sessions_active gauge",
            "crybits_server_sessions_active " + status.ActiveSessions.ToString(invariant),
            "# HELP crybits_server_content_ready Whether live content is published.",
            "# TYPE crybits_server_content_ready gauge",
            "crybits_server_content_ready " + (status.ContentReady ? "1" : "0"),
            "# HELP crybits_server_content_degraded Whether the content agent is degraded.",
            "# TYPE crybits_server_content_degraded gauge",
            "crybits_server_content_degraded " + (status.ContentDegraded ? "1" : "0"),
            "# HELP crybits_server_content_activation_failures Failed content activation attempts.",
            "# TYPE crybits_server_content_activation_failures counter",
            "crybits_server_content_activation_failures " + status.ContentActivationFailures.ToString(invariant),
            "# HELP crybits_server_content_revision_info The live content revision.",
            "# TYPE crybits_server_content_revision_info gauge",
            "crybits_server_content_revision_info{revision=\"" + status.ContentRevision.Value.ToString("D", invariant) + "\"} 1",
            "# HELP crybits_server_character_snapshots_saved Character snapshots written.",
            "# TYPE crybits_server_character_snapshots_saved counter",
            "crybits_server_character_snapshots_saved " + status.SavedCharacters.ToString(invariant),
            "# HELP crybits_server_character_snapshots_failed Character snapshots that failed.",
            "# TYPE crybits_server_character_snapshots_failed counter",
            "crybits_server_character_snapshots_failed " + status.FailedCharacters.ToString(invariant),
            "# HELP crybits_server_protocol_errors Protocol errors emitted by the server.",
            "# TYPE crybits_server_protocol_errors counter",
            "crybits_server_protocol_errors " + status.ProtocolErrors.ToString(invariant),
            "# HELP crybits_server_persistence_failures Persistence failures recorded by the server.",
            "# TYPE crybits_server_persistence_failures counter",
            "crybits_server_persistence_failures " + status.PersistenceFailures.ToString(invariant),
            "# HELP crybits_server_sessions_faulted Sessions whose process loop faulted.",
            "# TYPE crybits_server_sessions_faulted gauge",
            "crybits_server_sessions_faulted " + status.FaultedSessions.ToString(invariant),
            "# HELP crybits_server_tick_faults Authoritative ticks that faulted.",
            "# TYPE crybits_server_tick_faults counter",
            "crybits_server_tick_faults " + status.TickFaults.ToString(invariant),
            "# HELP crybits_server_commands_ready Whether a gameplay command decoder is bound.",
            "# TYPE crybits_server_commands_ready gauge",
            "crybits_server_commands_ready " + (status.CommandDecoderBound ? "1" : "0"),
            "# HELP crybits_server_commands_accepted Client commands accepted by ingress.",
            "# TYPE crybits_server_commands_accepted counter",
            "crybits_server_commands_accepted " + status.CommandsAccepted.ToString(invariant),
            "# HELP crybits_server_commands_rejected Client commands rejected by ingress.",
            "# TYPE crybits_server_commands_rejected counter",
            "crybits_server_commands_rejected " + status.CommandsRejected.ToString(invariant),
            "# HELP crybits_server_snapshots_sent Snapshots queued for a session.",
            "# TYPE crybits_server_snapshots_sent counter",
            "crybits_server_snapshots_sent " + status.SnapshotsSent.ToString(invariant),
            "# HELP crybits_server_snapshots_deferred Entity records a bandwidth budget deferred.",
            "# TYPE crybits_server_snapshots_deferred counter",
            "crybits_server_snapshots_deferred " + status.SnapshotsDeferred.ToString(invariant),
            "# HELP crybits_server_snapshots_coalesced Snapshots a slow client coalesced.",
            "# TYPE crybits_server_snapshots_coalesced counter",
            "crybits_server_snapshots_coalesced " + status.SnapshotsCoalesced.ToString(invariant),
            "# HELP crybits_server_interest_observers Observers the tick replicates.",
            "# TYPE crybits_server_interest_observers gauge",
            "crybits_server_interest_observers " + status.Observers.ToString(invariant),
            "# HELP crybits_server_interest_alias_exhaustions Observers whose lifetime alias budget is spent.",
            "# TYPE crybits_server_interest_alias_exhaustions counter",
            "crybits_server_interest_alias_exhaustions " + status.AliasExhaustions.ToString(invariant),
            "# HELP crybits_server_keyframes_requested Keyframe requests received.",
            "# TYPE crybits_server_keyframes_requested counter",
            "crybits_server_keyframes_requested " + status.KeyframeRequests.ToString(invariant),
            "# HELP crybits_server_keyframes_served Keyframe requests answered.",
            "# TYPE crybits_server_keyframes_served counter",
            "crybits_server_keyframes_served " + status.KeyframesServed.ToString(invariant),
            "# HELP crybits_server_keyframes_dropped Keyframe requests dropped as stale.",
            "# TYPE crybits_server_keyframes_dropped counter",
            "crybits_server_keyframes_dropped " + status.KeyframesDropped.ToString(invariant),
            "# HELP crybits_server_events_consumed Tick facts drained from the zone event batches.",
            "# TYPE crybits_server_events_consumed counter",
            "crybits_server_events_consumed " + status.EventsConsumed.ToString(invariant),
            "# HELP crybits_server_events_emitted Event frames queued for a session.",
            "# TYPE crybits_server_events_emitted counter",
            "crybits_server_events_emitted " + status.EventsEmitted.ToString(invariant),
            "# HELP crybits_server_events_skipped Facts skipped because the observer cannot resolve the subject.",
            "# TYPE crybits_server_events_skipped counter",
            "crybits_server_events_skipped " + status.EventsSkipped.ToString(invariant),
            "# HELP crybits_server_events_dropped Facts a tick batch capacity refused.",
            "# TYPE crybits_server_events_dropped counter",
            "crybits_server_events_dropped " + status.EventsDropped.ToString(invariant),
            "# HELP crybits_server_events_fanout_faults Observer emissions that threw.",
            "# TYPE crybits_server_events_fanout_faults counter",
            "crybits_server_events_fanout_faults " + status.EventFanOutFaults.ToString(invariant),
            string.Empty);
    }
}
