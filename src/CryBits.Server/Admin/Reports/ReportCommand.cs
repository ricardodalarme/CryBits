using System.Globalization;
using System.Text;
using CryBits.Content.Localization;
using CryBits.Core.Results;
using CryBits.Networking.Messages;
using CryBits.Server.Admin.Commands;
using CryBits.Server.Admin.Roles;
using CryBits.Server.Zones;

namespace CryBits.Server.Admin.Reports;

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
        if (admission != ReportAdmission.Accepted || report is null)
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
