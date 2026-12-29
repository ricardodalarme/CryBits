using CryBits.Core.Results;
using CryBits.Server.Admin.Roles;
using CryBits.Server.Moderation;

namespace CryBits.Server.Admin.Commands;

/// <summary>Removes a ban.</summary>
internal sealed class UnbanCommand : AdminCommandHandler
{
    private readonly AdminPlayers _players;
    private readonly IBanService? _bans;

    public UnbanCommand(AdminPlayers players, IBanService? bans = null)
    {
        _players = players;
        _bans = bans;
    }

    public override string Name => "unban";

    public override AdminPermission Permission => AdminPermission.Ban;

    public override Task<Result<AdminResult>> RunAsync(AdminCommand command, CancellationToken cancellationToken) =>
        UnbanAsync(command, cancellationToken);

    private async Task<Result<AdminResult>> UnbanAsync(AdminCommand command, CancellationToken cancellationToken)
    {
        if (command.Arguments.Count != 1 || string.IsNullOrWhiteSpace(command.Arguments[0]))
        {
            return Result<AdminResult>.Fail(
                AdminErrors.InvalidArgumentsError("Usage: unban <account|character|address>.")
            );
        }

        if (_bans is null)
        {
            return Result<AdminResult>.Fail(AdminErrors.UnavailableError("Ban persistence is not configured."));
        }

        var rawTarget = command.Arguments[0].Trim();
        var resolved = await _players.ResolveBanTargetForUnbanAsync(rawTarget, cancellationToken).ConfigureAwait(false);
        if (resolved.IsFailure)
        {
            return Result<AdminResult>.Fail(resolved.Error);
        }

        var removed = await _bans
            .UnbanAsync(resolved.Value.Kind, resolved.Value.Key, cancellationToken)
            .ConfigureAwait(false);
        if (removed.IsFailure)
        {
            return Result<AdminResult>.Fail(
                removed.Error.Code == BanErrors.NotFound
                    ? AdminErrors.NotFoundError(removed.Error.Message)
                    : removed.Error
            );
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["kind"] = resolved.Value.Kind.ToString(),
            ["target"] = resolved.Value.Key,
        };
        return Result<AdminResult>.Ok(
            new AdminResult(
                $"Removed the {resolved.Value.Kind.ToString().ToLowerInvariant()} ban for '{resolved.Value.Key}'.",
                values
            )
        );
    }
}
