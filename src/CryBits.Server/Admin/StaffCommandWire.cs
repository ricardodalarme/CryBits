using System.Collections.Immutable;
using CryBits.Networking.Messages;
using CryBits.Server.Sessions;

namespace CryBits.Server.Admin;

/// <summary>Turns a staff command from the wire into an administrative command and its result back.</summary>
internal static class StaffCommandWire
{
    public static async Task<StaffReply> ExecuteAsync(
        IAdminService admin,
        AdminCommandRequest request,
        string requestedBy,
        Guid accountId,
        byte accessLevel,
        CancellationToken cancellationToken
    )
    {
        var command = BuildAdminCommand(request, requestedBy, accountId, accessLevel);
        var result = await admin.ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return new StaffReply(AdminWireErrors.CodeFor(result.Error.Code), result.Error.Message);
        }

        var page =
            request.Action == AdminActionKind.Reports && TryReadReportsPage(result.Value, out var read)
                ? read
                : (AdminReportsPage?)null;
        return new StaffReply(0, result.Value.Message, page);
    }

    private static AdminCommand BuildAdminCommand(
        AdminCommandRequest request,
        string requestedBy,
        Guid accountId,
        byte accessLevel
    )
    {
        var arguments = request.Action switch
        {
            AdminActionKind.Kick => string.IsNullOrEmpty(request.Text)
                ? [request.Target]
                : [request.Target, request.Text],
            AdminActionKind.Ban or AdminActionKind.Mute => ModerationArguments(request),
            AdminActionKind.Unban or AdminActionKind.Unmute or AdminActionKind.RevokeRole => [request.Target],
            AdminActionKind.Report or AdminActionKind.AssignRole => [request.Target, request.Text],
            AdminActionKind.Teleport =>
            [
                request.Target,
                request.Map.ToString("D", System.Globalization.CultureInfo.InvariantCulture),
                request.X.ToString(System.Globalization.CultureInfo.InvariantCulture),
                request.Y.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ],
            AdminActionKind.Announce => [request.Text],
            AdminActionKind.Reports when request.X > 0 && request.Y > 0 =>
            [
                request.X.ToString(System.Globalization.CultureInfo.InvariantCulture),
                request.Y.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ],
            AdminActionKind.Reports when request.X > 0 =>
            [
                request.X.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ],
            _ => [],
        };
        var name = request.Action switch
        {
            AdminActionKind.Kick => "kick",
            AdminActionKind.Ban => "ban",
            AdminActionKind.Unban => "unban",
            AdminActionKind.Mute => "mute",
            AdminActionKind.Unmute => "unmute",
            AdminActionKind.Teleport => "teleport",
            AdminActionKind.Announce => "announce",
            AdminActionKind.SaveAll => "save-all",
            AdminActionKind.ReloadContent => "reload-content",
            AdminActionKind.Report => "report",
            AdminActionKind.Reports => "reports",
            AdminActionKind.AssignRole => "assign-role",
            AdminActionKind.RevokeRole => "revoke-role",
            _ => "unknown",
        };
        return new AdminCommand(name, arguments, requestedBy)
        {
            RequesterAccountId = accountId,
            AccessLevel = accessLevel,
        };
    }

    private static string[] ModerationArguments(AdminCommandRequest request)
    {
        var arguments = new List<string>(3) { request.Target };
        if (request.X > 0)
        {
            arguments.Add(DurationToken(request.X));
        }

        if (!string.IsNullOrEmpty(request.Text))
        {
            arguments.Add(request.Text);
        }

        return [.. arguments];
    }

    private static string DurationToken(int minutes)
    {
        if (minutes % 1440 == 0)
        {
            return (minutes / 1440).ToString(System.Globalization.CultureInfo.InvariantCulture) + "d";
        }

        if (minutes % 60 == 0)
        {
            return (minutes / 60).ToString(System.Globalization.CultureInfo.InvariantCulture) + "h";
        }

        return minutes.ToString(System.Globalization.CultureInfo.InvariantCulture) + "m";
    }

    private static bool TryReadReportsPage(AdminResult result, out AdminReportsPage page)
    {
        page = default;
        var values = result.Values;
        if (
            !TryInt(values, "page", out var number)
            || !TryInt(values, "pageSize", out var pageSize)
            || !TryInt(values, "count", out var total)
        )
        {
            return false;
        }

        var entries = ImmutableArray.CreateBuilder<ReportEntry>();
        for (
            var index = 0;
            values.ContainsKey(
                "report." + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".number"
            );
            index++
        )
        {
            var key = "report." + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (
                !values.TryGetValue(key + ".number", out var rawNumber)
                || !long.TryParse(
                    rawNumber,
                    System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var entryNumber
                )
                || !values.TryGetValue(key + ".target", out var target)
                || !values.TryGetValue(key + ".reason", out var reason)
                || !values.TryGetValue(key + ".reportedBy", out var reportedBy)
                || !values.TryGetValue(key + ".reportedAt", out var rawAt)
                || !long.TryParse(
                    rawAt,
                    System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var reportedAt
                )
            )
            {
                return false;
            }

            entries.Add(new ReportEntry(entryNumber, target, reason, reportedBy, reportedAt));
        }

        page = new AdminReportsPage(0, number, pageSize, total, entries.ToImmutable());
        return true;

        static bool TryInt(IReadOnlyDictionary<string, string> source, string key, out int value)
        {
            value = 0;
            return source.TryGetValue(key, out var text)
                && int.TryParse(
                    text,
                    System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out value
                );
        }
    }

    private static class AdminWireErrors
    {
        /// <summary>The code a request that needs a second member of staff answers with.</summary>
        public const ushort ApprovalPending = 11;

        public static ushort CodeFor(string code) =>
            code switch
            {
                AdminErrors.Unauthorized => 2,
                AdminErrors.NotFound or AdminErrors.UnknownCommand => 3,
                AdminErrors.Unavailable or AdminErrors.ReloadUnavailable => 4,
                AdminErrors.PersistenceFailed => StaffReply.PersistenceFailed,
                AdminErrors.SaveFailed => 6,
                AdminErrors.ReloadFailed => 7,
                AdminErrors.DevelopmentOnly => 8,
                AdminErrors.RateLimited => 9,
                AdminErrors.LimitExceeded => 10,
                AdminErrors.ApprovalPending => ApprovalPending,
                _ => 1,
            };
    }
}
