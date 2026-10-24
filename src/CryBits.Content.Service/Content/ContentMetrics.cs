using System.Diagnostics.Metrics;

namespace CryBits.Content.Service.Content;

/// <summary>
/// Minimal process metrics for content lifecycle operations.
/// </summary>
/// <remarks>
/// The counters are exposed on <c>/metrics</c> in the Prometheus text format. They contain operation
/// outcomes only; no revision content, actor token, or request payload is recorded.
/// </remarks>
public sealed class ContentMetrics
{
    /// <summary>The meter name.</summary>
    public const string MeterName = "CryBits.Content.Service";

    private long _published;
    private long _publishFailures;
    private long _promoted;
    private long _rolledBack;
    private long _promoteConflicts;

    /// <summary>Creates the metrics and instruments.</summary>
    public ContentMetrics()
    {
        var meter = new Meter(MeterName);
        PublishedCounter = meter.CreateCounter<long>("content.revision.published");
        PublishFailureCounter = meter.CreateCounter<long>("content.revision.publish_failed");
        PromotedCounter = meter.CreateCounter<long>("content.revision.promoted");
        RolledBackCounter = meter.CreateCounter<long>("content.revision.rolled_back");
        PromoteConflictCounter = meter.CreateCounter<long>("content.revision.promote_conflict");
    }

    /// <summary>The published-revision counter.</summary>
    public Counter<long> PublishedCounter { get; }

    /// <summary>The failed-publish counter.</summary>
    public Counter<long> PublishFailureCounter { get; }

    /// <summary>The promoted-revision counter.</summary>
    public Counter<long> PromotedCounter { get; }

    /// <summary>The rollback counter.</summary>
    public Counter<long> RolledBackCounter { get; }

    /// <summary>The promotion-conflict counter.</summary>
    public Counter<long> PromoteConflictCounter { get; }

    /// <summary>Records a successful publish.</summary>
    public void RecordPublished()
    {
        Interlocked.Increment(ref _published);
        PublishedCounter.Add(1);
    }

    /// <summary>Records a failed publish attempt.</summary>
    public void RecordPublishFailure()
    {
        Interlocked.Increment(ref _publishFailures);
        PublishFailureCounter.Add(1);
    }

    /// <summary>Records a promotion or rollback.</summary>
    /// <param name="rollback">Whether the operation was a rollback.</param>
    public void RecordPromoted(bool rollback)
    {
        if (rollback)
        {
            Interlocked.Increment(ref _rolledBack);
            RolledBackCounter.Add(1);
        }
        else
        {
            Interlocked.Increment(ref _promoted);
            PromotedCounter.Add(1);
        }
    }

    /// <summary>Records a promotion conflict.</summary>
    public void RecordPromoteConflict()
    {
        Interlocked.Increment(ref _promoteConflicts);
        PromoteConflictCounter.Add(1);
    }

    /// <summary>Formats the current counters as Prometheus text.</summary>
    /// <returns>The metrics exposition.</returns>
    public string ToPrometheusText() =>
        string.Join(
            '\n',
            "# HELP content_revision_published_total Successfully published revisions.",
            "# TYPE content_revision_published_total counter",
            FormattableString.Invariant($"content_revision_published_total {Interlocked.Read(ref _published)}"),
            "# HELP content_revision_publish_failed_total Failed publish attempts.",
            "# TYPE content_revision_publish_failed_total counter",
            FormattableString.Invariant($"content_revision_publish_failed_total {Interlocked.Read(ref _publishFailures)}"),
            "# HELP content_revision_promoted_total Promotions to live.",
            "# TYPE content_revision_promoted_total counter",
            FormattableString.Invariant($"content_revision_promoted_total {Interlocked.Read(ref _promoted)}"),
            "# HELP content_revision_rolled_back_total Rollbacks to a previous revision.",
            "# TYPE content_revision_rolled_back_total counter",
            FormattableString.Invariant($"content_revision_rolled_back_total {Interlocked.Read(ref _rolledBack)}"),
            "# HELP content_revision_promote_conflict_total Promotion conflicts.",
            "# TYPE content_revision_promote_conflict_total counter",
            FormattableString.Invariant($"content_revision_promote_conflict_total {Interlocked.Read(ref _promoteConflicts)}"),
            string.Empty);
}
