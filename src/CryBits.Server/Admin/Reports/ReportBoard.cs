using CryBits.Networking.Messages;

namespace CryBits.Server.Admin.Reports;

/// <summary>One report a player sent to the staff.</summary>
/// <param name="Number">The order number, starting at one.</param>
/// <param name="Target">The player or account the report names.</param>
/// <param name="Reason">What the reporter wrote.</param>
/// <param name="ReportedBy">Who sent the report, for the written record.</param>
/// <param name="ReportedByAccountId">The reporting account, or empty when none is known.</param>
/// <param name="ReportedAt">When the report arrived.</param>
internal sealed record StaffReport(
    long Number,
    string Target,
    string Reason,
    string ReportedBy,
    Guid ReportedByAccountId,
    DateTimeOffset ReportedAt
);

/// <summary>The outcome of trying to add a report to the board.</summary>
internal enum ReportAdmission
{
    /// <summary>The report was stored.</summary>
    Accepted = 0,

    /// <summary>The reporter sent a report too soon after the last one.</summary>
    Cooldown = 1,

    /// <summary>The reporter already sent the most reports allowed in the window.</summary>
    LimitReached = 2,
}

/// <summary>
/// The bounded in-memory list of player reports that staff with the read-reports right can see.
/// </summary>
/// <remarks>
/// Reports expire after <see cref="Retention"/>, the board evicts its oldest report instead of staying
/// full, and each reporter has a short cooldown and a window cap so one account cannot flood it. It never
/// does I/O and is safe to call from any thread.
/// </remarks>
internal sealed class ReportBoard
{
    /// <summary>The most reports the board keeps before evicting the oldest.</summary>
    public const int Capacity = 200;

    /// <summary>The most reports one reporter may send inside <see cref="ReporterWindow"/>.</summary>
    public const int MaxPerReporter = 5;

    /// <summary>How long a report stays on the board.</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromHours(24);

    /// <summary>The window in which <see cref="MaxPerReporter"/> applies.</summary>
    public static readonly TimeSpan ReporterWindow = TimeSpan.FromHours(1);

    /// <summary>The wait between two reports from the same reporter.</summary>
    public static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(30);

    private readonly Lock _gate = new();
    private readonly List<StaffReport> _reports = [];
    private long _next;

    /// <summary>Tries to add one report.</summary>
    /// <param name="target">The player or account named.</param>
    /// <param name="reason">What the reporter wrote.</param>
    /// <param name="reportedBy">Who sent the report.</param>
    /// <param name="reportedByAccountId">The reporting account, or empty.</param>
    /// <param name="now">The current time, used for the cooldown, window and expiry.</param>
    /// <param name="report">The stored report when accepted.</param>
    /// <returns>Whether the report was accepted, or why it was refused.</returns>
    public ReportAdmission TryAdd(
        string target,
        string reason,
        string reportedBy,
        Guid reportedByAccountId,
        DateTimeOffset now,
        out StaffReport report
    )
    {
        lock (_gate)
        {
            PruneLocked(now);
            var key = ReporterKey(reportedByAccountId, reportedBy);
            var recent = 0;
            var last = default(DateTimeOffset);
            var hasLast = false;
            foreach (var existing in _reports)
            {
                if (!string.Equals(ReporterKey(existing), key, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!hasLast || existing.ReportedAt > last)
                {
                    last = existing.ReportedAt;
                    hasLast = true;
                }

                if (now - existing.ReportedAt < ReporterWindow)
                {
                    recent++;
                }
            }

            if (hasLast && now - last < Cooldown)
            {
                report = null!;
                return ReportAdmission.Cooldown;
            }

            if (recent >= MaxPerReporter)
            {
                report = null!;
                return ReportAdmission.LimitReached;
            }

            if (_reports.Count >= Capacity)
            {
                // Keep the newest reports: the oldest is evicted instead of blocking everyone until restart.
                _reports.RemoveAt(0);
            }

            report = new StaffReport(
                ++_next,
                AdminText.Clamp(target, AdminReportsPage.MaxTargetBytes),
                AdminText.Clamp(reason, AdminReportsPage.MaxReasonBytes),
                AdminText.Clamp(reportedBy, AdminReportsPage.MaxReportedByBytes),
                reportedByAccountId,
                now
            );
            _reports.Add(report);
            return ReportAdmission.Accepted;
        }
    }

    /// <summary>Returns the reports that have not expired, newest first.</summary>
    /// <param name="now">The current time, used to expire old reports.</param>
    /// <returns>A copy of the reports in newest-first order.</returns>
    public StaffReport[] NewestFirst(DateTimeOffset now)
    {
        lock (_gate)
        {
            PruneLocked(now);
            var copy = new StaffReport[_reports.Count];
            for (var index = 0; index < _reports.Count; index++)
            {
                copy[index] = _reports[_reports.Count - 1 - index];
            }

            return copy;
        }
    }

    private void PruneLocked(DateTimeOffset now)
    {
        for (var index = _reports.Count - 1; index >= 0; index--)
        {
            if (now - _reports[index].ReportedAt >= Retention)
            {
                _reports.RemoveAt(index);
            }
        }
    }

    private static string ReporterKey(StaffReport report) => ReporterKey(report.ReportedByAccountId, report.ReportedBy);

    private static string ReporterKey(Guid accountId, string reportedBy) =>
        accountId != Guid.Empty ? "a:" + accountId.ToString("D") : "r:" + reportedBy;
}
