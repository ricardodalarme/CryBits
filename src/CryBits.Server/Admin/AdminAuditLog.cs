using CryBits.Core.Results;
using CryBits.Persistence.Records;
using CryBits.Server.Admin.Roles;
using CryBits.Server.Saving;
using CryBits.Server.Zones;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Admin;

/// <summary>Records every administrative command that runs or is refused.</summary>
internal sealed class AdminAuditLog
{
    private const int MaxRecentAuditKeys = 32;
    private static readonly TimeSpan AuditCoalesceWindow = TimeSpan.FromMinutes(1);

    private readonly Lock _coalesceGate = new();
    private readonly Dictionary<(string Requester, string Bucket, string ErrorCode), DateTimeOffset> _recent = [];
    private readonly ILogger _logger;
    private readonly IPersistenceStoreFactory? _store;
    private readonly ContentHost? _content;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the audit log.</summary>
    /// <param name="logger">The audit logger.</param>
    /// <param name="store">The persistence scope factory, or <see langword="null"/> when audit persistence is disabled.</param>
    /// <param name="content">The server's content, or <see langword="null"/> when there is none.</param>
    /// <param name="timeProvider">The clock.</param>
    public AdminAuditLog(
        ILogger logger,
        IPersistenceStoreFactory? store,
        ContentHost? content,
        TimeProvider timeProvider
    )
    {
        _logger = logger;
        _store = store;
        _content = content;
        _timeProvider = timeProvider;
    }

    /// <summary>Audits a result, reporting a successful command as failed when its audit could not be written.</summary>
    /// <param name="command">The command.</param>
    /// <param name="role">The built-in role used for the audit row.</param>
    /// <param name="outcome">The outcome text.</param>
    /// <param name="errorCode">The error code, or empty on success.</param>
    /// <param name="result">The command result.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>The original result, or the audit failure when it was successful.</returns>
    public async Task<Result<AdminResult>> AuditFailureAwareAsync(
        AdminCommand command,
        AdminRole role,
        string outcome,
        string errorCode,
        Result<AdminResult> result,
        CancellationToken cancellationToken
    )
    {
        var audited = await AuditAsync(command, role, outcome, errorCode, cancellationToken).ConfigureAwait(false);
        if (audited.IsFailure && result.IsSuccess)
        {
            return Result<AdminResult>.Fail(audited.Error);
        }

        return result;
    }

    /// <summary>Writes one audit row.</summary>
    /// <param name="command">The command.</param>
    /// <param name="role">The built-in role used for the audit row.</param>
    /// <param name="outcome">The outcome text.</param>
    /// <param name="errorCode">The error code, or empty on success.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>Success, or the audit failure.</returns>
    public async Task<Result> AuditAsync(
        AdminCommand command,
        AdminRole role,
        string outcome,
        string errorCode,
        CancellationToken cancellationToken
    )
    {
        // A player report is ordinary player traffic, not an administrative act: auditing every one would
        // let a hostile client turn allowed reports or rate-limit refusals into unbounded database writes.
        if (
            !HostAdminAuthorization.IsHost(command.RequestedBy)
            && string.Equals(command.Name?.Trim(), "report", StringComparison.OrdinalIgnoreCase)
        )
        {
            return Result.Ok();
        }

        var (roleId, roleName) = ContentRoleOf(command.StaffRoleId);
        var record = new AdminAuditRecord(
            Guid.CreateVersion7(),
            _timeProvider.GetUtcNow(),
            Truncate(
                string.IsNullOrWhiteSpace(command.RequestedBy) ? "unknown" : command.RequestedBy,
                AdminAuditRecord.MaxTextLength
            ),
            command.RequesterAccountId,
            (byte)role,
            Truncate(
                string.IsNullOrWhiteSpace(command.Name) ? "unknown" : command.Name.Trim(),
                AdminAuditRecord.MaxTextLength
            ),
            TargetOf(command),
            outcome,
            Truncate(errorCode ?? string.Empty, AdminAuditRecord.MaxTextLength),
            roleId,
            roleName
        );

        if (_store is null)
        {
            return Result.Ok();
        }

        var coalesced =
            string.Equals(outcome, "denied", StringComparison.Ordinal)
            || string.Equals(errorCode, AdminErrors.UnknownCommand, StringComparison.Ordinal);
        if (coalesced && !TryReserveCoalescedAudit(record, outcome))
        {
            return Result.Ok();
        }

        try
        {
            await using var scope = await _store.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
            var written = await scope.AdminAudit.RecordAsync(record, cancellationToken).ConfigureAwait(false);
            if (written.IsFailure)
            {
                _logger.LogError(
                    "Recording the admin audit for {Command} requested by {Requester} failed with {ErrorCode}.",
                    record.Command,
                    record.Requester,
                    written.Error.Code
                );
                return Result.Fail(
                    AdminErrors.PersistenceFailedError($"The admin audit could not be recorded: {written.Error.Code}.")
                );
            }

            return Result.Ok();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogError(
                exception,
                "Recording the admin audit for {Command} requested by {Requester} threw.",
                record.Command,
                record.Requester
            );
            return Result.Fail(AdminErrors.PersistenceFailedError("The admin audit could not be recorded."));
        }
    }

    /// <summary>The command target text written in the audit row.</summary>
    /// <param name="command">The command.</param>
    /// <returns>The joined arguments, truncated for the column.</returns>
    internal static string TargetOf(AdminCommand command)
    {
        if (command.Arguments.Count == 0)
        {
            return string.Empty;
        }

        var joined = string.Join(
            ' ',
            command
                .Arguments.Where(static argument => !string.IsNullOrWhiteSpace(argument))
                .Select(static argument => argument.Trim())
        );
        return Truncate(joined, AdminAuditRecord.MaxTextLength);
    }

    private bool TryReserveCoalescedAudit(AdminAuditRecord record, string outcome)
    {
        var now = _timeProvider.GetUtcNow();
        var key = (
            record.Requester,
            string.Equals(record.ErrorCode, AdminErrors.UnknownCommand, StringComparison.Ordinal)
                ? "unknown"
                : record.Command,
            record.ErrorCode
        );

        lock (_coalesceGate)
        {
            List<(string Requester, string Bucket, string ErrorCode)>? expired = null;
            foreach (var pair in _recent)
            {
                if (now - pair.Value >= AuditCoalesceWindow)
                {
                    expired ??= [];
                    expired.Add(pair.Key);
                }
            }

            if (expired is not null)
            {
                foreach (var stale in expired)
                {
                    _recent.Remove(stale);
                }
            }

            if (_recent.ContainsKey(key))
            {
                _logger.LogDebug(
                    "Coalesced the {Outcome} admin audit for {Command} requested by {Requester}.",
                    outcome,
                    record.Command,
                    record.Requester
                );
                return false;
            }

            if (_recent.Count >= MaxRecentAuditKeys)
            {
                _logger.LogWarning(
                    "Suppressed the {Outcome} admin audit for {Command} requested by {Requester}; the audit coalescing table is full.",
                    outcome,
                    record.Command,
                    record.Requester
                );
                return false;
            }

            _recent[key] = now;
            return true;
        }
    }

    private (Guid RoleId, string RoleName) ContentRoleOf(Guid roleId)
    {
        if (roleId == Guid.Empty)
        {
            return (Guid.Empty, string.Empty);
        }

        var content = _content?.Snapshot;
        if (content is null)
        {
            return (roleId, string.Empty);
        }

        foreach (var role in content.Definitions.StaffRoles.All)
        {
            if (role.Id.Value == roleId)
            {
                var name =
                    content.Localization.TryGet(role.Name, out var localized) && !string.IsNullOrWhiteSpace(localized)
                        ? localized
                        : role.Name.Value;
                return (roleId, Truncate(name, AdminAuditRecord.MaxTextLength));
            }
        }

        return (roleId, string.Empty);
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
