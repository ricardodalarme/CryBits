using System.Globalization;
using CryBits.Core.Results;
using CryBits.Persistence.Records;
using CryBits.Server.Accounts.Login;
using CryBits.Server.Admin.Roles;
using CryBits.Server.Moderation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CryBits.Server.Admin.Commands;

/// <summary>Issues a password reset token.</summary>
internal sealed class ResetAccountCommand : AdminCommandHandler
{
    private readonly IAccountRecoveryService? _recovery;
    private readonly AdminPlayers _players;
    private readonly ILogger _logger;

    public ResetAccountCommand(
        AdminPlayers players,
        IAccountRecoveryService? recovery = null,
        ILogger<ResetAccountCommand>? logger = null
    )
    {
        _recovery = recovery;
        _players = players;
        _logger = logger ?? NullLogger<ResetAccountCommand>.Instance;
    }

    public override string Name => "reset-account";

    public override bool IsStrongAction => true;

    public override AdminPermission Permission => AdminPermission.ResetAccount;

    public override Task<Result<AdminResult>> RunAsync(AdminCommand command, CancellationToken cancellationToken) =>
        ResetAccountAsync(command, cancellationToken);

    private async Task<Result<AdminResult>> ResetAccountAsync(AdminCommand command, CancellationToken cancellationToken)
    {
        if (_recovery is null)
        {
            return Result<AdminResult>.Fail(AdminErrors.InvalidArgumentsError("Account recovery is not configured."));
        }

        if (command.Arguments.Count != 1 || string.IsNullOrWhiteSpace(command.Arguments[0]))
        {
            return Result<AdminResult>.Fail(AdminErrors.InvalidArgumentsError("Usage: reset-account <username>."));
        }

        var username = command.Arguments[0].Trim();
        if (await _players.FindAccountAsync(username, cancellationToken).ConfigureAwait(false) is { } account)
        {
            var scoped = await _players
                .CheckMapScopeAsync(
                    command,
                    new BanTarget(BanKind.Account, account.Id.ToString("D")),
                    cancellationToken
                )
                .ConfigureAwait(false);
            if (scoped.IsFailure)
            {
                return Result<AdminResult>.Fail(scoped.Error);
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
        }

        var issued = await _recovery.IssueAdminResetTokenAsync(username, cancellationToken).ConfigureAwait(false);
        if (issued.IsFailure)
        {
            return Result<AdminResult>.Fail(issued.Error);
        }

        _logger.LogInformation(
            "Admin command reset-account for {Username} was requested by {Requester} and issued a reset token.",
            username,
            command.RequestedBy
        );

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["resetToken"] = issued.Value.ResetToken,
            ["expiresAt"] = issued.Value.ExpiresAt.ToString("O", CultureInfo.InvariantCulture),
        };
        return Result<AdminResult>.Ok(
            new AdminResult(
                $"Issued a single-use reset token for '{username}'. The player uses it to set a new password.",
                values
            )
        );
    }
}
