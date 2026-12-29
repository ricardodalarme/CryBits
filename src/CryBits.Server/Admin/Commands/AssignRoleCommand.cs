using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Results;
using CryBits.Persistence.Records;
using CryBits.Server.Admin.Roles;
using CryBits.Server.Saving;
using CryBits.Server.Zones;

namespace CryBits.Server.Admin.Commands;

/// <summary>Assigns a content-defined staff role to an account.</summary>
internal sealed class AssignRoleCommand : AdminCommandHandler
{
    private readonly AdminPlayers _players;
    private readonly IPersistenceStoreFactory? _store;
    private readonly ContentHost? _content;
    private readonly TimeProvider _timeProvider;

    public AssignRoleCommand(
        AdminPlayers players,
        IPersistenceStoreFactory? store = null,
        ContentHost? content = null,
        TimeProvider? timeProvider = null
    )
    {
        _players = players;
        _store = store;
        _content = content;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public override string Name => "assign-role";

    public override bool IsStrongAction => true;

    public override AdminPermission Permission => AdminPermission.AssignRoles;

    public override async Task<Result<AdminResult>> RunAsync(AdminCommand command, CancellationToken cancellationToken)
    {
        if (
            command.Arguments.Count != 2
            || string.IsNullOrWhiteSpace(command.Arguments[0])
            || string.IsNullOrWhiteSpace(command.Arguments[1])
        )
        {
            return Result<AdminResult>.Fail(AdminErrors.InvalidArgumentsError("Usage: assign-role <account> <role>."));
        }

        if (_store is null)
        {
            return Result<AdminResult>.Fail(AdminErrors.UnavailableError("Staff role persistence is not configured."));
        }

        var content = _content?.Snapshot;
        if (content is null)
        {
            return Result<AdminResult>.Fail(AdminErrors.UnavailableError("Live content is not ready."));
        }

        var username = command.Arguments[0].Trim();
        var account = await _players.FindAccountAsync(username, cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            return Result<AdminResult>.Fail(AdminErrors.NotFoundError($"No account matches '{username}'."));
        }

        var ranked = await _players
            .CheckRankAsync(
                command,
                account.Id,
                (byte)Math.Clamp((int)account.Access, 0, byte.MaxValue),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (ranked.IsFailure)
        {
            return Result<AdminResult>.Fail(ranked.Error);
        }

        var selector = command.Arguments[1].Trim();
        var role = FindRole(content, selector);
        if (role is null)
        {
            return Result<AdminResult>.Fail(AdminErrors.NotFoundError($"No staff role matches '{selector}'."));
        }

        var roleRights = AdminPermissions.ForRights(role.Rights);
        var requesterRights = AdminPermissions.RightsOf(command);
        var extra = roleRights & ~requesterRights;
        if (!command.IsOwner && command.RequestedBy != HostAdminAuthorization.HostRequester)
        {
            if (extra != AdminPermission.None)
            {
                return Result<AdminResult>.Fail(AdminRefusals.GrantRight(command, extra, content));
            }

            if (ExceedsLimitsOrRules(command, role))
            {
                return Result<AdminResult>.Fail(AdminRefusals.GrantRole(command, content));
            }
        }

        var assignment = new StaffRoleAssignmentRecord(
            account.Id,
            role.Id.Value,
            command.RequestedBy,
            _timeProvider.GetUtcNow()
        );
        await using var scope = await _store.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var stored = await scope.StaffRoles.AssignAsync(assignment, cancellationToken).ConfigureAwait(false);
        if (stored.IsFailure)
        {
            return Result<AdminResult>.Fail(
                AdminErrors.PersistenceFailedError($"The staff role could not be stored: {stored.Error.Code}.")
            );
        }

        var nameKey = role.Name;
        var roleName =
            content.Localization.TryGet(nameKey, out var localized) && !string.IsNullOrWhiteSpace(localized)
                ? localized
                : nameKey.Value;
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["account"] = account.Id.ToString("D"),
            ["username"] = account.UsernameDisplay,
            ["role"] = role.Id.Value.ToString("D"),
            ["roleName"] = roleName,
        };
        return Result<AdminResult>.Ok(
            new AdminResult($"Assigned the staff role '{roleName}' to account '{account.UsernameDisplay}'.", values)
        );
    }

    private static bool ExceedsLimitsOrRules(AdminCommand command, StaffRoleDefinition role)
    {
        if (role.Rights.HasFlag(StaffRight.Ban) && command.MaxBanHours is { } maxBan && role.MaxBanHours > maxBan)
        {
            return true;
        }

        if (role.Rights.HasFlag(StaffRight.Mute) && command.MaxMuteHours is { } maxMute && role.MaxMuteHours > maxMute)
        {
            return true;
        }

        if (!command.AllowedMaps.IsDefaultOrEmpty)
        {
            if (role.AllowedMaps.IsEmpty)
            {
                return true;
            }

            foreach (var map in role.AllowedMaps)
            {
                if (!command.AllowedMaps.Contains(map))
                {
                    return true;
                }
            }
        }

        return (command.NeedsSecondStaff && !role.NeedsSecondStaff)
            || (command.RequiresExtraLogin && !role.ExtraLoginStep)
            || (command.CannotTradeOrDrop && !role.CannotTradeOrDrop)
            || (command.HiddenFromRankings && !role.HiddenFromRankings);
    }

    private static StaffRoleDefinition? FindRole(ContentSnapshot content, string selector)
    {
        var roles = content.Definitions.StaffRoles.All;
        if (Guid.TryParse(selector, out var id) && id != Guid.Empty)
        {
            foreach (var role in roles)
            {
                if (role.Id.Value == id)
                {
                    return role;
                }
            }
        }

        foreach (var role in roles)
        {
            if (string.Equals(role.Name.Value, selector, StringComparison.OrdinalIgnoreCase))
            {
                return role;
            }

            if (
                content.Localization.TryGet(role.Name, out var localized)
                && string.Equals(localized, selector, StringComparison.OrdinalIgnoreCase)
            )
            {
                return role;
            }
        }

        return null;
    }
}

/// <summary>Removes the staff role of an account.</summary>
internal sealed class RevokeRoleCommand : AdminCommandHandler
{
    private readonly AdminPlayers _players;
    private readonly IPersistenceStoreFactory? _store;

    public RevokeRoleCommand(AdminPlayers players, IPersistenceStoreFactory? store = null)
    {
        _players = players;
        _store = store;
    }

    public override string Name => "revoke-role";

    public override bool IsStrongAction => true;

    public override AdminPermission Permission => AdminPermission.AssignRoles;

    public override async Task<Result<AdminResult>> RunAsync(AdminCommand command, CancellationToken cancellationToken)
    {
        if (command.Arguments.Count != 1 || string.IsNullOrWhiteSpace(command.Arguments[0]))
        {
            return Result<AdminResult>.Fail(AdminErrors.InvalidArgumentsError("Usage: revoke-role <account>."));
        }

        if (_store is null)
        {
            return Result<AdminResult>.Fail(AdminErrors.UnavailableError("Staff role persistence is not configured."));
        }

        var username = command.Arguments[0].Trim();
        var account = await _players.FindAccountAsync(username, cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            return Result<AdminResult>.Fail(AdminErrors.NotFoundError($"No account matches '{username}'."));
        }

        var ranked = await _players
            .CheckRankAsync(
                command,
                account.Id,
                (byte)Math.Clamp((int)account.Access, 0, byte.MaxValue),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (ranked.IsFailure)
        {
            return Result<AdminResult>.Fail(ranked.Error);
        }

        await using var scope = await _store.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var revoked = await scope.StaffRoles.RevokeAsync(account.Id, cancellationToken).ConfigureAwait(false);
        if (revoked.IsFailure)
        {
            return Result<AdminResult>.Fail(
                revoked.Error.Code == PersistenceErrors.NotFound
                    ? AdminErrors.NotFoundError($"Account '{account.UsernameDisplay}' holds no staff role.")
                    : AdminErrors.PersistenceFailedError($"The staff role could not be revoked: {revoked.Error.Code}.")
            );
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["account"] = account.Id.ToString("D"),
            ["username"] = account.UsernameDisplay,
        };
        return Result<AdminResult>.Ok(
            new AdminResult($"Revoked the staff role of account '{account.UsernameDisplay}'.", values)
        );
    }
}
