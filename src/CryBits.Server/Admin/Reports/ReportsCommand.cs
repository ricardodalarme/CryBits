using System.Globalization;
using System.Text;
using CryBits.Core.Results;
using CryBits.Networking.Messages;
using CryBits.Server.Admin.Commands;
using CryBits.Server.Admin.Roles;
using CryBits.Server.Zones;

namespace CryBits.Server.Admin.Reports;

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
