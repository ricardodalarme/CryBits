using CryBits.Server.Zones;

namespace CryBits.Server.Admin;

/// <summary>Holds strong administrative commands until a second member of staff runs the same one.</summary>
internal sealed class AdminApprovals
{
    private const int MaxPendingApprovals = 256;
    private static readonly TimeSpan ApprovalWindow = TimeSpan.FromMinutes(5);

    private readonly Lock _gate = new();
    private readonly Dictionary<string, PendingApproval> _approvals = [with(StringComparer.Ordinal)];
    private readonly TimeProvider _timeProvider;
    private readonly ContentHost? _content;

    /// <summary>Creates the approval hold.</summary>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="content">The server's content, or <see langword="null"/> when there is none.</param>
    public AdminApprovals(TimeProvider timeProvider, ContentHost? content)
    {
        _timeProvider = timeProvider;
        _content = content;
    }

    /// <summary>
    /// Returns the waiting result when the action needs a second different member of staff, or
    /// <see langword="null"/> when the matching pending action exists and this requester's call is the second one.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <param name="name">The command name.</param>
    /// <returns>The waiting result, or <see langword="null"/> when the command may run.</returns>
    public AdminResult? HoldForSecondStaff(AdminCommand command, string name)
    {
        var requester =
            command.RequesterAccountId != Guid.Empty
                ? "a:" + command.RequesterAccountId.ToString("D")
                : "r:" + command.RequestedBy;
        var key = name.ToLowerInvariant() + "\u001f" + string.Join('\u001f', command.Arguments);
        var now = _timeProvider.GetUtcNow();
        lock (_gate)
        {
            List<string>? expired = null;
            PendingApproval? oldest = null;
            string? oldestKey = null;
            foreach (var pair in _approvals)
            {
                if (now - pair.Value.CreatedAt > ApprovalWindow)
                {
                    expired ??= [];
                    expired.Add(pair.Key);
                }
                else if (oldest is null || pair.Value.CreatedAt < oldest.CreatedAt)
                {
                    oldest = pair.Value;
                    oldestKey = pair.Key;
                }
            }

            if (expired is not null)
            {
                foreach (var stale in expired)
                {
                    _approvals.Remove(stale);
                }
            }

            if (_approvals.TryGetValue(key, out var pending))
            {
                if (!string.Equals(pending.Requester, requester, StringComparison.Ordinal))
                {
                    _approvals.Remove(key);
                    return null;
                }

                return Waiting(command);
            }

            if (_approvals.Count >= MaxPendingApprovals && oldestKey is not null)
            {
                _approvals.Remove(oldestKey);
            }

            _approvals[key] = new PendingApproval(requester, now);
            return Waiting(command);
        }

        AdminResult Waiting(AdminCommand current)
        {
            var message = AdminRefusals.Localized(
                _content?.Snapshot,
                "admin.approval.needed",
                "This action needs a second member of staff to run the same command within 5 minutes."
            );
            return new AdminResult(
                message,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["command"] = current.Name,
                    ["approval"] = "waiting",
                }
            );
        }
    }

    private sealed record PendingApproval(string Requester, DateTimeOffset CreatedAt);
}
