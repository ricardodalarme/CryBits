using System.Globalization;
using CryBits.Core.Results;
using CryBits.Server.Admin.Roles;
using CryBits.Server.Sessions;

namespace CryBits.Server.Admin.Commands;

/// <summary>Ends the sessions of a player.</summary>
internal sealed class KickCommand : AdminCommandHandler
{
    private readonly ISessionManager _sessions;
    private readonly AdminPlayers _players;

    public KickCommand(ISessionManager sessions, AdminPlayers players)
    {
        _sessions = sessions;
        _players = players;
    }

    public override string Name => "kick";

    public override AdminPermission Permission => AdminPermission.Kick;

    public override Task<Result<AdminResult>> RunAsync(AdminCommand command, CancellationToken cancellationToken) =>
        KickAsync(command, cancellationToken);

    private async Task<Result<AdminResult>> KickAsync(AdminCommand command, CancellationToken cancellationToken)
    {
        if (command.Arguments.Count < 1 || string.IsNullOrWhiteSpace(command.Arguments[0]))
        {
            return Result<AdminResult>.Fail(AdminErrors.InvalidArgumentsError("Usage: kick <player> [reason]."));
        }

        var target = command.Arguments[0].Trim();
        var reason = command.Arguments.Count > 1 ? string.Join(' ', command.Arguments.Skip(1)).Trim() : string.Empty;
        var accountId = _players.FindOnlineAccountId(target);
        var disconnected = 0;

        foreach (var actor in _sessions.Sessions)
        {
            if (!MatchesKick(actor, target, accountId))
            {
                continue;
            }

            var scoped = _players.CheckMapScope(command, AdminPlayers.MapOf(actor));
            if (scoped.IsFailure)
            {
                return Result<AdminResult>.Fail(scoped.Error);
            }

            var ranked = await _players
                .CheckRankAsync(command, actor.AccountId, actor.AccessLevel, cancellationToken)
                .ConfigureAwait(false);
            if (ranked.IsFailure)
            {
                return Result<AdminResult>.Fail(ranked.Error);
            }
        }

        foreach (var actor in _sessions.Sessions)
        {
            if (!MatchesKick(actor, target, accountId))
            {
                continue;
            }

            if (actor.State == SessionState.Closed || actor.HasDisconnected)
            {
                continue;
            }

            actor.RequestAbort(SessionCloseReason.Kicked);
            disconnected++;
        }

        if (disconnected == 0)
        {
            return Result<AdminResult>.Fail(AdminErrors.NotFoundError($"No online player matches '{target}'."));
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["target"] = target,
            ["disconnected"] = disconnected.ToString(CultureInfo.InvariantCulture),
        };
        if (reason.Length > 0)
        {
            values["reason"] = reason;
        }

        return Result<AdminResult>.Ok(
            new AdminResult($"Kicked {disconnected} session(s) matching '{target}'.", values)
        );
    }

    private static bool MatchesKick(SessionActor actor, string target, Guid? accountId) =>
        AdminPlayers.MatchesPlayer(actor, target, accountId)
        || string.Equals(actor.Id.Value.ToString("D"), target, StringComparison.OrdinalIgnoreCase);
}
