using System.Globalization;
using CryBits.Core.Results;
using CryBits.Persistence.Records;
using CryBits.Server.Admin.Roles;
using CryBits.Server.Moderation;
using CryBits.Server.Sessions;
using CryBits.Server.Zones;

namespace CryBits.Server.Admin.Commands;

/// <summary>Stores a ban and ends the sessions it covers.</summary>
internal sealed class BanCommand : AdminCommandHandler
{
    private readonly ISessionManager _sessions;
    private readonly AdminPlayers _players;
    private readonly IBanService? _bans;
    private readonly TimeProvider _timeProvider;
    private readonly ContentHost? _content;

    public BanCommand(
        ISessionManager sessions,
        AdminPlayers players,
        IBanService? bans = null,
        TimeProvider? timeProvider = null,
        ContentHost? content = null
    )
    {
        _sessions = sessions;
        _players = players;
        _bans = bans;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _content = content;
    }

    public override string Name => "ban";

    public override bool IsStrongAction => true;

    public override AdminPermission Permission => AdminPermission.Ban;

    public override Task<Result<AdminResult>> RunAsync(AdminCommand command, CancellationToken cancellationToken) =>
        BanAsync(command, cancellationToken);

    private async Task<Result<AdminResult>> BanAsync(AdminCommand command, CancellationToken cancellationToken)
    {
        var content = _content?.Snapshot;
        string Localize(string key, string fallback) => AdminRefusals.Localized(content, key, fallback);

        if (command.Arguments.Count < 1 || string.IsNullOrWhiteSpace(command.Arguments[0]))
        {
            return Result<AdminResult>.Fail(
                AdminErrors.InvalidArgumentsError(
                    Localize("admin.ban.usage", "Usage: ban <account|character|address> [30m|12h|3d] [reason].")
                )
            );
        }

        if (_bans is null)
        {
            return Result<AdminResult>.Fail(AdminErrors.UnavailableError("Ban persistence is not configured."));
        }

        var rawTarget = command.Arguments[0].Trim();
        var index = 1;
        TimeSpan? requested = null;
        if (command.Arguments.Count > 1 && AdminDuration.TryParse(command.Arguments[1], out var duration))
        {
            requested = duration;
            index = 2;
        }

        DateTimeOffset? expiresAt;
        if (command.MaxBanHours is { } maxHours)
        {
            if (maxHours <= 0)
            {
                return Result<AdminResult>.Fail(AdminRefusals.NoBan(content));
            }

            var limit = TimeSpan.FromHours(maxHours);
            if (requested is { } asked && asked > limit)
            {
                return Result<AdminResult>.Fail(AdminRefusals.BanLimit(maxHours, content));
            }

            expiresAt = _timeProvider.GetUtcNow() + (requested ?? limit);
        }
        else
        {
            expiresAt = requested is { } asked ? _timeProvider.GetUtcNow() + asked : null;
        }

        var resolved = await _players.ResolveBanTargetAsync(rawTarget, cancellationToken).ConfigureAwait(false);
        if (resolved.IsFailure)
        {
            return Result<AdminResult>.Fail(resolved.Error);
        }

        var scoped = await _players
            .CheckMapScopeAsync(command, resolved.Value, cancellationToken)
            .ConfigureAwait(false);
        if (scoped.IsFailure)
        {
            return Result<AdminResult>.Fail(scoped.Error);
        }

        var ranked = await _players.CheckRankAsync(command, resolved.Value, cancellationToken).ConfigureAwait(false);
        if (ranked.IsFailure)
        {
            return Result<AdminResult>.Fail(ranked.Error);
        }

        var reason = command.Arguments.Count > index ? string.Join(' ', command.Arguments.Skip(index)).Trim() : null;
        var stored = await _bans
            .BanUntilAsync(
                resolved.Value.Kind,
                resolved.Value.Key,
                reason,
                command.RequestedBy,
                expiresAt,
                cancellationToken
            )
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
            ["expiresAt"] = stored.Value.ExpiresAt?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
        };
        if (reason is not null)
        {
            values["reason"] = reason;
        }

        var until = stored.Value.ExpiresAt is { } ends
            ? Localize("admin.time.until", " until {at}")
                .Replace("{at}", ends.ToString("O", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            : string.Empty;
        var reasonSuffix = reason is not null
            ? Localize("admin.ban.reason_suffix", " Reason: {reason}.")
                .Replace("{reason}", reason, StringComparison.Ordinal)
            : string.Empty;
        var message = Localize(
                "admin.ban.done",
                "Banned {kind} '{target}'{until} and disconnected {disconnected} session(s).{reason}"
            )
            .Replace("{kind}", resolved.Value.Kind.ToString().ToLowerInvariant(), StringComparison.Ordinal)
            .Replace("{target}", resolved.Value.Key, StringComparison.Ordinal)
            .Replace("{until}", until, StringComparison.Ordinal)
            .Replace("{disconnected}", disconnected.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{reason}", reasonSuffix, StringComparison.Ordinal);
        return Result<AdminResult>.Ok(new AdminResult(message, values));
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
                BanKind.Address => string.Equals(actor.RemoteAddress, target.Key, StringComparison.OrdinalIgnoreCase),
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
