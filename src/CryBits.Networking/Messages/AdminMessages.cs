using CryBits.Contracts.Modules;
using System.Collections.Immutable;

namespace CryBits.Networking.Messages;

/// <summary>The administrative actions a client with an administrative role may request.</summary>
public enum AdminActionKind : byte
{
    /// <summary>Disconnect a player.</summary>
    Kick = 0,

    /// <summary>Persist a ban and disconnect matching sessions.</summary>
    Ban = 1,

    /// <summary>Remove a persistent ban.</summary>
    Unban = 2,

    /// <summary>Block a character's chat.</summary>
    Mute = 3,

    /// <summary>Allow a muted character to chat again.</summary>
    Unmute = 4,

    /// <summary>Move a character to a map tile.</summary>
    Teleport = 5,

    /// <summary>Send a server announcement to players.</summary>
    Announce = 6,

    /// <summary>Flush active character saves.</summary>
    SaveAll = 7,

    /// <summary>Reload the live content bundle.</summary>
    ReloadContent = 8,

    /// <summary>Send a report to the staff; every active player may request it.</summary>
    Report = 9,

    /// <summary>List the reports players sent.</summary>
    Reports = 10,

    /// <summary>Assign a staff role to an account.</summary>
    AssignRole = 11,

    /// <summary>Revoke the staff role of an account.</summary>
    RevokeRole = 12,
}

/// <summary>An administrative command sent by an authenticated client.</summary>
/// <param name="Action">The action to request.</param>
/// <param name="Target">The player, account, character or address the action names, or blank.</param>
/// <param name="Text">The reason or announcement text, or blank.</param>
/// <param name="Map">The destination map for a teleport, or empty.</param>
/// <param name="X">
/// The destination tile X for a teleport, the requested page for a report list, or the duration in minutes
/// for a ban or mute; zero keeps the command's default.
/// </param>
/// <param name="Y">The destination tile Y for a teleport, or the page size for a report list.</param>
[Message("net.admin_command")]
public readonly partial record struct AdminCommandRequest(
    AdminActionKind Action,
    string Target,
    string Text,
    Guid Map,
    int X,
    int Y) : IBoundedMessage
{
    string? IBoundedMessage.Violation() =>
        MessageLimits.Text(Target, 128) ?? MessageLimits.Text(Text, 256);
}

/// <summary>The outcome of one administrative command request.</summary>
/// <param name="ErrorCode">Zero on success, otherwise a stable administrative failure code number.</param>
/// <param name="Message">A human-readable summary that never contains a secret.</param>
[Message("net.admin_result")]
public readonly partial record struct AdminCommandResult(ushort ErrorCode, string Message) : IBoundedMessage
{
    string? IBoundedMessage.Violation() => MessageLimits.Text(Message, 256);
}

/// <summary>One report in a page of the staff report list.</summary>
/// <param name="Number">The order number of the report.</param>
/// <param name="Target">The player or account the report names.</param>
/// <param name="Reason">What the reporter wrote.</param>
/// <param name="ReportedBy">Who sent the report.</param>
/// <param name="ReportedAtUnixMilliseconds">When the report arrived, in UTC Unix milliseconds.</param>
public readonly record struct ReportEntry(
    long Number,
    string Target,
    string Reason,
    string ReportedBy,
    long ReportedAtUnixMilliseconds);

/// <summary>One page of the staff report list, sent in answer to the reports action.</summary>
/// <param name="ErrorCode">Zero on success, otherwise a stable administrative failure code number.</param>
/// <param name="Page">The one-based page number.</param>
/// <param name="PageSize">How many reports one page holds.</param>
/// <param name="Total">How many reports exist in total.</param>
/// <param name="Reports">The reports on this page, newest first.</param>
[Message("net.admin_reports_page")]
public readonly partial record struct AdminReportsPage(
    ushort ErrorCode,
    int Page,
    int PageSize,
    int Total,
    ImmutableArray<ReportEntry> Reports) : IBoundedMessage
{
    /// <summary>The most reports one page may carry.</summary>
    public const int MaxPageSize = 50;

    /// <summary>The largest report target in UTF-8 bytes.</summary>
    public const int MaxTargetBytes = 64;

    /// <summary>The largest report reason in UTF-8 bytes.</summary>
    public const int MaxReasonBytes = 256;

    /// <summary>The largest reporting requester in UTF-8 bytes.</summary>
    public const int MaxReportedByBytes = 128;

    string? IBoundedMessage.Violation()
    {
        if (Reports.IsDefault)
        {
            return null;
        }

        if (Reports.Length > MaxPageSize)
        {
            return $"More than {MaxPageSize} reports on one page.";
        }

        foreach (var report in Reports)
        {
            if (MessageLimits.Text(report.Target, MaxTargetBytes) is { } violation)
            {
                return violation;
            }

            if (MessageLimits.Text(report.Reason, MaxReasonBytes) is { } reasonViolation)
            {
                return reasonViolation;
            }

            if (MessageLimits.Text(report.ReportedBy, MaxReportedByBytes) is { } byViolation)
            {
                return byViolation;
            }
        }

        return null;
    }
}
