using System.Globalization;
using CryBits.Core.Results;
using CryBits.Persistence.Models;
using CryBits.Server.Sessions;

namespace CryBits.Server.Admin;

/// <summary>Stores a ban and ends the sessions it covers.</summary>
internal sealed class BanCommand : AdminCommandHandler
{
    private readonly ISessionManager _sessions;
    private readonly AdminPlayers _players;
    private readonly IBanService? _bans;

    public BanCommand(ISessionManager sessions, AdminPlayers players, IBanService? bans)
    {
        _sessions = sessions;
        _players = players;
        _bans = bans;
    }

    public override string Name => "ban";

    public override AdminPermission Permission => AdminPermission.Ban;

    public override Task<Result<AdminResult>> RunAsync(AdminCommand command, CancellationToken cancellationToken) =>
        BanAsync(command, cancellationToken);

    private async Task<Result<AdminResult>> BanAsync(
        AdminCommand command,
        CancellationToken cancellationToken)
    {
        if (command.Arguments.Count is < 1 or > 2 || string.IsNullOrWhiteSpace(command.Arguments[0]))
        {
            return Result<AdminResult>.Fail(
                AdminErrors.InvalidArgumentsError("Usage: ban <account|character|address> [reason]."));
        }

        if (_bans is null)
        {
            return Result<AdminResult>.Fail(
                AdminErrors.UnavailableError("Ban persistence is not configured."));
        }

        var rawTarget = command.Arguments[0].Trim();
        var resolved = await _players.ResolveBanTargetAsync(rawTarget, cancellationToken).ConfigureAwait(false);
        if (resolved.IsFailure)
        {
            return Result<AdminResult>.Fail(resolved.Error);
        }

        var ranked = await _players.CheckRankAsync(command, resolved.Value, cancellationToken).ConfigureAwait(false);
        if (ranked.IsFailure)
        {
            return Result<AdminResult>.Fail(ranked.Error);
        }

        var reason = command.Arguments.Count > 1
            ? string.Join(' ', command.Arguments.Skip(1)).Trim()
            : null;
        var stored = await _bans
            .BanAsync(resolved.Value.Kind, resolved.Value.Key, reason, command.RequestedBy, cancellationToken)
            .ConfigureAwait(false);
        if (stored.IsFailure)
        {
            return Result<AdminResult>.Fail(stored.Error);
        }

        var disconnected = DisconnectBanned(resolved.Value);

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["kind"] = resolved.Value.Kind.ToString(),
            ["target"] = resolved.Value.Key,
            ["disconnected"] = disconnected.ToString(CultureInfo.InvariantCulture),
        };
        return Result<AdminResult>.Ok(
            new AdminResult(
                $"Banned {resolved.Value.Kind.ToString().ToLowerInvariant()} '{resolved.Value.Key}' and disconnected {disconnected} session(s).",
                values));
    }

    private int DisconnectBanned(BanTarget target)
    {
        var disconnected = 0;
        Guid accountId;
        Guid characterId;
        switch (target.Kind)
        {
            case BanKind.Account:
                accountId = AdminPlayers.ParseTargetId(target.Key);
                characterId = Guid.Empty;
                break;
            case BanKind.Character:
                accountId = Guid.Empty;
                characterId = AdminPlayers.ParseTargetId(target.Key);
                break;
            default:
                accountId = Guid.Empty;
                characterId = Guid.Empty;
                break;
        }

        foreach (var actor in _sessions.Sessions)
        {
            if (actor.State == SessionState.Closed || actor.HasDisconnected)
            {
                continue;
            }

            var matches = target.Kind switch
            {
                BanKind.Account => actor.AccountId == accountId,
                BanKind.Character => actor.CharacterId == characterId,
                BanKind.Address => string.Equals(
                    actor.RemoteAddress,
                    target.Key,
                    StringComparison.OrdinalIgnoreCase),
                _ => false,
            };
            if (!matches)
            {
                continue;
            }

            actor.RequestAbort(SessionCloseReason.Banned);
            disconnected++;
        }

        return disconnected;
    }
}
