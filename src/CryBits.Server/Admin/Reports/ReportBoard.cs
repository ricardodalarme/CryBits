using System.Globalization;
using System.Text;
using CryBits.Content.Localization;
using CryBits.Core.Results;
using CryBits.Networking.Messages;
using CryBits.Server.Admin.Commands;
using CryBits.Server.Admin.Roles;
using CryBits.Server.Zones;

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

/// <summary>Sends a player report to the staff; every active player may run it.</summary>
internal sealed class ReportCommand : AdminCommandHandler
{
    private readonly ReportBoard _board;
    private readonly TimeProvider _timeProvider;
    private readonly ContentHost? _content;

    public ReportCommand(ReportBoard board, TimeProvider? timeProvider = null, ContentHost? content = null)
    {
        _board = board;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _content = content;
    }

    public override string Name => "report";

    public override AdminPermission Permission => AdminPermission.None;

    public override Task<Result<AdminResult>> RunAsync(AdminCommand command, CancellationToken cancellationToken)
    {
        if (
            command.Arguments.Count < 2
            || string.IsNullOrWhiteSpace(command.Arguments[0])
            || string.IsNullOrWhiteSpace(command.Arguments[1])
        )
        {
            return Task.FromResult(
                Result<AdminResult>.Fail(
                    AdminErrors.InvalidArgumentsError(
                        Localize("admin.report.usage", "Usage: report <player> <reason>.")
                    )
                )
            );
        }

        var target = command.Arguments[0].Trim();
        var reason = string.Join(' ', command.Arguments.Skip(1)).Trim();
        if (Encoding.UTF8.GetByteCount(target) > AdminReportsPage.MaxTargetBytes)
        {
            return Task.FromResult(
                Result<AdminResult>.Fail(
                    AdminErrors.InvalidArgumentsError(
                        Localize(
                            "admin.report.target_limit",
                            $"A report target must be at most {AdminReportsPage.MaxTargetBytes} bytes."
                        )
                    )
                )
            );
        }

        if (reason.Length == 0 || Encoding.UTF8.GetByteCount(reason) > AdminReportsPage.MaxReasonBytes)
        {
            return Task.FromResult(
                Result<AdminResult>.Fail(
                    AdminErrors.InvalidArgumentsError(
                        Localize(
                            "admin.report.reason_limit",
                            $"A report reason must be 1 to {AdminReportsPage.MaxReasonBytes} bytes."
                        )
                    )
                )
            );
        }

        var now = _timeProvider.GetUtcNow();
        var admission = _board.TryAdd(
            target,
            reason,
            command.RequestedBy,
            command.RequesterAccountId,
            now,
            out var report
        );
        if (admission != ReportAdmission.Accepted)
        {
            return Task.FromResult(
                Result<AdminResult>.Fail(
                    admission == ReportAdmission.Cooldown
                        ? new Error(
                            AdminErrors.RateLimited,
                            Localize("admin.report.cooldown", "You are sending reports too quickly. Wait a moment.")
                        )
                        : new Error(
                            AdminErrors.RateLimited,
                            Localize("admin.report.limit", "You have sent too many reports. Try again later.")
                        )
                )
            );
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["number"] = report.Number.ToString(CultureInfo.InvariantCulture),
            ["target"] = report.Target,
            ["reason"] = report.Reason,
        };
        return Task.FromResult(
            Result<AdminResult>.Ok(
                new AdminResult(Localize("admin.report.sent", "Your report was sent to the staff."), values)
            )
        );

        string Localize(string key, string fallback)
        {
            var content = _content?.Snapshot;
            return
                content is not null
                && content.Localization.TryGet(new LocalizationKey(key), out var localized)
                && !string.IsNullOrWhiteSpace(localized)
                ? localized
                : fallback;
        }
    }
}

/// <summary>Lists the reports players sent, for a staff role with the read-reports right.</summary>
internal sealed class ReportsCommand : AdminCommandHandler
{
    private readonly ReportBoard _board;
    private readonly TimeProvider _timeProvider;
    private readonly ContentHost? _content;

    public ReportsCommand(ReportBoard board, TimeProvider? timeProvider = null, ContentHost? content = null)
    {
        _board = board;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _content = content;
    }

    public override string Name => "reports";

    public override AdminPermission Permission => AdminPermission.ReadReports;

    public override Task<Result<AdminResult>> RunAsync(AdminCommand command, CancellationToken cancellationToken)
    {
        var page = 1;
        var pageSize = 20;
        if (
            command.Arguments.Count > 2
            || (
                command.Arguments.Count >= 1
                && (
                    !int.TryParse(command.Arguments[0], NumberStyles.None, CultureInfo.InvariantCulture, out page)
                    || page < 1
                )
            )
            || (
                command.Arguments.Count == 2
                && (
                    !int.TryParse(command.Arguments[1], NumberStyles.None, CultureInfo.InvariantCulture, out pageSize)
                    || pageSize is < 1 or > AdminReportsPage.MaxPageSize
                )
            )
        )
        {
            return Task.FromResult(
                Result<AdminResult>.Fail(
                    AdminErrors.InvalidArgumentsError(
                        AdminRefusals.Localized(
                            _content?.Snapshot,
                            "admin.reports.usage",
                            $"Usage: reports [page] [page size 1 to {AdminReportsPage.MaxPageSize}]."
                        )
                    )
                )
            );
        }

        var all = _board.NewestFirst(_timeProvider.GetUtcNow());
        var pages = Math.Max(1, (all.Length + pageSize - 1) / pageSize);
        var start = (page - 1) * pageSize;
        var pageReports = start >= all.Length ? [] : all[start..Math.Min(all.Length, start + pageSize)];

        var listed = new StringBuilder();
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["count"] = all.Length.ToString(CultureInfo.InvariantCulture),
            ["page"] = page.ToString(CultureInfo.InvariantCulture),
            ["pageSize"] = pageSize.ToString(CultureInfo.InvariantCulture),
            ["pages"] = pages.ToString(CultureInfo.InvariantCulture),
        };
        for (var index = 0; index < pageReports.Length; index++)
        {
            var report = pageReports[index];
            if (index > 0)
            {
                listed.Append('\n');
            }

            listed
                .Append('#')
                .Append(report.Number.ToString(CultureInfo.InvariantCulture))
                .Append(' ')
                .Append(report.Target)
                .Append(": ")
                .Append(report.Reason);
            var key = "report." + index.ToString(CultureInfo.InvariantCulture);
            values[key + ".number"] = report.Number.ToString(CultureInfo.InvariantCulture);
            values[key + ".target"] = report.Target;
            values[key + ".reason"] = report.Reason;
            values[key + ".reportedBy"] = report.ReportedBy;
            values[key + ".reportedAt"] = report
                .ReportedAt.ToUnixTimeMilliseconds()
                .ToString(CultureInfo.InvariantCulture);
        }

        values["list"] = listed.ToString();
        var content = _content?.Snapshot;
        string message;
        if (all.Length == 0)
        {
            message = AdminRefusals.Localized(content, "admin.reports.empty", "There are no staff reports.");
        }
        else if (pageReports.Length == 0)
        {
            message = AdminRefusals
                .Localized(
                    content,
                    "admin.reports.empty_page",
                    "Page {page} of {pages} has no staff reports; {count} total."
                )
                .Replace("{page}", page.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("{pages}", pages.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("{count}", all.Length.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        }
        else
        {
            var first = pageReports[0];
            message = AdminRefusals
                .Localized(
                    content,
                    "admin.reports.summary",
                    "Page {page}/{pages} of {count} staff report(s). #{number} {target}: {reason}"
                )
                .Replace("{page}", page.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("{pages}", pages.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("{count}", all.Length.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("{number}", first.Number.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("{target}", first.Target, StringComparison.Ordinal)
                .Replace("{reason}", first.Reason, StringComparison.Ordinal);
        }

        return Task.FromResult(Result<AdminResult>.Ok(new AdminResult(AdminText.Fit(message, 256), values)));
    }
}

/// <summary>Shortens a message to fit the administrative wire result.</summary>
internal static class AdminText
{
    /// <summary>Returns the longest prefix of <paramref name="text"/> that fits in <paramref name="maxBytes"/> UTF-8 bytes.</summary>
    /// <param name="text">The text.</param>
    /// <param name="maxBytes">The byte limit.</param>
    /// <returns>The original text when it fits, or a prefix with an ellipsis.</returns>
    public static string Fit(string text, int maxBytes)
    {
        if (Encoding.UTF8.GetByteCount(text) <= maxBytes)
        {
            return text;
        }

        if (maxBytes <= 3)
        {
            return Clamp(text, Math.Max(0, maxBytes));
        }

        return Clamp(text, maxBytes - 3) + "...";
    }

    /// <summary>Returns the longest prefix of <paramref name="text"/> that fits in <paramref name="maxBytes"/> UTF-8 bytes.</summary>
    /// <param name="text">The text.</param>
    /// <param name="maxBytes">The byte limit.</param>
    /// <returns>The original text when it fits, or its longest valid UTF-8 prefix.</returns>
    public static string Clamp(string text, int maxBytes)
    {
        if (maxBytes <= 0)
        {
            return string.Empty;
        }

        if (Encoding.UTF8.GetByteCount(text) <= maxBytes)
        {
            return text;
        }

        var bytes = 0;
        var length = 0;
        while (length < text.Length)
        {
            var width = char.IsHighSurrogate(text[length]) && length + 1 < text.Length ? 2 : 1;
            var next = Encoding.UTF8.GetByteCount(text.AsSpan(length, width));
            if (bytes + next > maxBytes)
            {
                break;
            }

            bytes += next;
            length += width;
        }

        return text[..length];
    }
}
