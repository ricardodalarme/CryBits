using CryBits.Core.Ids;
using CryBits.Server.Composition;

namespace CryBits.Server.Tests.LiveContent;

/// <summary>
/// Health and metrics coverage for the content branches of the server status.
/// </summary>
public sealed class ContentHealthReportingTests
{
    private static readonly ContentRevision Revision =
        new(Guid.Parse("abababab-0000-0000-0000-00000000000a"));

    /// <summary>A degraded agent with live content reports degraded health.</summary>
    [Fact]
    public void Degraded_content_with_live_revision_is_degraded()
    {
        var status = RunningStatus() with { ContentReady = true, ContentDegraded = true };

        var (health, description) = ServerHealthPolicy.Evaluate(status);

        Assert.Equal(ServerHealth.Degraded, health);
        Assert.Contains("previous revision stays live", description, StringComparison.Ordinal);
    }

    /// <summary>A degraded agent that never published says content is not ready.</summary>
    [Fact]
    public void Degraded_content_without_a_live_revision_says_content_is_not_ready()
    {
        var status = RunningStatus() with { ContentReady = false, ContentDegraded = true };

        var (health, description) = ServerHealthPolicy.Evaluate(status);

        Assert.Equal(ServerHealth.Degraded, health);
        Assert.Contains("content is not ready", description, StringComparison.Ordinal);
        Assert.DoesNotContain("previous revision", description, StringComparison.Ordinal);
    }

    /// <summary>A degraded agent does not mask tick faults.</summary>
    [Fact]
    public void Degraded_content_with_tick_faults_reports_the_tick_fault()
    {
        var status = RunningStatus() with
        {
            ContentReady = false,
            ContentDegraded = true,
            TickFaults = 2,
        };

        var (health, description) = ServerHealthPolicy.Evaluate(status);

        Assert.Equal(ServerHealth.Degraded, health);
        Assert.Contains("ticks faulted", description, StringComparison.Ordinal);
    }

    /// <summary>The scrape text exposes degradation, the failure count, and the live revision.</summary>
    [Fact]
    public void Metrics_text_exposes_the_content_branches()
    {
        var status = RunningStatus() with
        {
            ContentReady = true,
            ContentDegraded = true,
            ContentActivationFailures = 3,
            ContentRevision = Revision,
        };

        var text = ServerMetricsText.Render(status);

        Assert.Contains("crybits_server_content_ready 1", text, StringComparison.Ordinal);
        Assert.Contains("crybits_server_content_degraded 1", text, StringComparison.Ordinal);
        Assert.Contains("crybits_server_content_activation_failures 3", text, StringComparison.Ordinal);
        Assert.Contains(
            $"crybits_server_content_revision_info{{revision=\"{Revision.Value:D}\"}} 1",
            text,
            StringComparison.Ordinal);
    }

    /// <summary>The scrape text does not report a stale per-revision series when nothing is live.</summary>
    [Fact]
    public void Metrics_text_reports_the_empty_revision()
    {
        var text = ServerMetricsText.Render(RunningStatus());

        Assert.Contains("crybits_server_content_degraded 0", text, StringComparison.Ordinal);
        Assert.Contains("crybits_server_content_activation_failures 0", text, StringComparison.Ordinal);
        Assert.Contains(
            "crybits_server_content_revision_info{revision=\"00000000-0000-0000-0000-000000000000\"} 1",
            text,
            StringComparison.Ordinal);
    }

    private static ServerRuntimeStatus RunningStatus() =>
        new(
            IsRunning: true,
            IsStopping: false,
            ActiveSessions: 0,
            ContentReady: false,
            SavedCharacters: 0,
            FailedCharacters: 0,
            ProtocolErrors: 0,
            PersistenceFailures: 0,
            FaultedSessions: 0,
            Accepting: true);
}
