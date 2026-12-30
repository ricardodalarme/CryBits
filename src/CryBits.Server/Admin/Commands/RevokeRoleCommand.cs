using CryBits.Core.Results;
using CryBits.Persistence.Records;
using CryBits.Server.Admin.Roles;
using CryBits.Server.Saving;

namespace CryBits.Server.Admin.Commands;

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
