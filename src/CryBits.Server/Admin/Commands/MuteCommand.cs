using System.Globalization;
using CryBits.Core.Results;
using CryBits.Persistence.Records;
using CryBits.Server.Accounts.Login;
using CryBits.Server.Admin.Roles;
using CryBits.Server.Moderation;
using CryBits.Server.Saving;
using CryBits.Server.Zones;

namespace CryBits.Server.Admin.Commands;

/// <summary>Silences an account, or lifts the mute.</summary>
internal class MuteCommand : AdminCommandHandler
{
    private readonly AdminPlayers _players;
    private readonly ModerationCache? _moderation;
    private readonly IPersistenceStoreFactory? _store;
    private readonly TimeProvider _timeProvider;
    private readonly ContentHost? _content;
    private readonly bool _muted;

    public MuteCommand(
        AdminPlayers players,
        ModerationCache? moderation = null,
        IPersistenceStoreFactory? store = null,
        TimeProvider? timeProvider = null,
        ContentHost? content = null
    )
        : this(players, moderation, store, timeProvider, muted: true, content) { }

    protected MuteCommand(
        AdminPlayers players,
        ModerationCache? moderation,
        IPersistenceStoreFactory? store,
        TimeProvider? timeProvider,
        bool muted,
        ContentHost? content
    )
    {
        _players = players;
        _moderation = moderation;
        _store = store;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _content = content;
        _muted = muted;
    }

    public override string Name => _muted ? "mute" : "unmute";

    public override AdminPermission Permission => AdminPermission.Mute;

    public override Task<Result<AdminResult>> RunAsync(AdminCommand command, CancellationToken cancellationToken) =>
        MuteAsync(command, _muted, cancellationToken);

    private async Task<Result<AdminResult>> MuteAsync(
        AdminCommand command,
        bool muted,
        CancellationToken cancellationToken
    )
    {
        var content = _content?.Snapshot;
        string Localize(string key, string fallback) => AdminRefusals.Localized(content, key, fallback);

        if (
            command.Arguments.Count < 1
            || string.IsNullOrWhiteSpace(command.Arguments[0])
            || (!muted && command.Arguments.Count != 1)
        )
        {
            return Result<AdminResult>.Fail(
                AdminErrors.InvalidArgumentsError(
                    muted
                        ? Localize("admin.mute.usage", "Usage: mute <player> [30m|12h|3d] [reason].")
                        : Localize("admin.unmute.usage", "Usage: unmute <player>.")
                )
            );
        }

        if (_moderation is null)
        {
            return Result<AdminResult>.Fail(AdminErrors.UnavailableError("Moderation state is not configured."));
        }

        TimeSpan? requested = null;
        var reasonIndex = 1;
        if (muted && command.Arguments.Count > 1 && AdminDuration.TryParse(command.Arguments[1], out var duration))
        {
            requested = duration;
            reasonIndex = 2;
        }

        var reason =
            muted && command.Arguments.Count > reasonIndex
                ? string.Join(' ', command.Arguments.Skip(reasonIndex)).Trim()
                : null;
        if (string.IsNullOrEmpty(reason))
        {
            reason = null;
        }

        var now = _timeProvider.GetUtcNow();
        DateTimeOffset? expiresAt = null;
        if (muted)
        {
            if (command.MaxMuteHours is { } maxHours)
            {
                if (maxHours <= 0)
                {
                    return Result<AdminResult>.Fail(AdminRefusals.NoMute(content));
                }

                var limit = TimeSpan.FromHours(maxHours);
                if (requested is { } asked && asked > limit)
                {
                    return Result<AdminResult>.Fail(AdminRefusals.MuteLimit(maxHours, content));
                }

                expiresAt = now + (requested ?? limit);
            }
            else if (requested is { } asked)
            {
                expiresAt = now + asked;
            }
        }

        // An online character name first, as for kick; otherwise an account name, so a mute can be lifted
        // or applied while the player is away.
        var target = command.Arguments[0].Trim();
        var accountId = _players.FindOnlineAccountId(target)
            ?? (await _players.FindAccountAsync(target, cancellationToken).ConfigureAwait(false))?.Id;
        if (accountId is not { } id)
        {
            return Result<AdminResult>.Fail(
                AdminErrors.NotFoundError(
                    Localize("admin.mute.not_found", "No online player or account matches '{target}'.")
                        .Replace("{target}", target, StringComparison.Ordinal)
                )
            );
        }

        var scoped = await _players
            .CheckMapScopeAsync(command, new BanTarget(BanKind.Account, id.ToString("D")), cancellationToken)
            .ConfigureAwait(false);
        if (scoped.IsFailure)
        {
            return Result<AdminResult>.Fail(scoped.Error);
        }

        var ranked = await _players
            .CheckRankAsync(command, new BanTarget(BanKind.Account, id.ToString("D")), cancellationToken)
            .ConfigureAwait(false);
        if (ranked.IsFailure)
        {
            return Result<AdminResult>.Fail(ranked.Error);
        }

        var wasMuted = _moderation.IsMuted(id);
        if (_store is not null)
        {
            await using var scope = await _store.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
            var account = await scope.Accounts.GetAsync(id, cancellationToken).ConfigureAwait(false);
            if (account.IsFailure)
            {
                return Result<AdminResult>.Fail(
                    AdminErrors.PersistenceFailedError($"The account could not be read: {account.Error.Code}.")
                );
            }

            var storedUntil = account.Value.MuteExpiresAt;
            wasMuted |=
                (account.Value.Status & AccountStatusPolicy.Muted) != 0 && (storedUntil is null || storedUntil > now);
            var status = muted
                ? (short)(account.Value.Status | AccountStatusPolicy.Muted)
                : (short)(account.Value.Status & ~AccountStatusPolicy.Muted);
            var nextUntil = muted ? expiresAt : null;
            if (status != account.Value.Status || nextUntil != account.Value.MuteExpiresAt)
            {
                var stored = await scope
                    .Accounts.UpdateAsync(
                        account.Value with
                        {
                            Status = status,
                            MuteExpiresAt = nextUntil,
                            UpdatedAt = now,
                        },
                        account.Value.Version,
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                if (stored.IsFailure)
                {
                    return Result<AdminResult>.Fail(
                        AdminErrors.PersistenceFailedError($"The mute could not be stored: {stored.Error.Code}.")
                    );
                }
            }
        }

        if (muted)
        {
            _moderation.MuteUntil(id, expiresAt);
        }
        else
        {
            _moderation.Unmute(id);
            if (!wasMuted)
            {
                return Result<AdminResult>.Fail(
                    AdminErrors.NotFoundError(
                        Localize("admin.mute.not_muted", "'{target}' is not muted.")
                            .Replace("{target}", target, StringComparison.Ordinal)
                    )
                );
            }
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["target"] = target,
            ["account"] = id.ToString("D"),
            ["muted"] = muted.ToString(CultureInfo.InvariantCulture),
            ["expiresAt"] = expiresAt?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
        };
        if (reason is not null)
        {
            values["reason"] = reason;
        }

        var until =
            muted && expiresAt is { } ends
                ? Localize("admin.time.until", " until {at}")
                    .Replace("{at}", ends.ToString("O", CultureInfo.InvariantCulture), StringComparison.Ordinal)
                : string.Empty;
        var reasonSuffix = reason is not null
            ? Localize("admin.mute.reason_suffix", " Reason: {reason}.")
                .Replace("{reason}", reason, StringComparison.Ordinal)
            : string.Empty;
        var message = muted
            ? Localize("admin.mute.done", "Muted the account of '{target}'{until}.{reason}")
                .Replace("{target}", target, StringComparison.Ordinal)
                .Replace("{until}", until, StringComparison.Ordinal)
                .Replace("{reason}", reasonSuffix, StringComparison.Ordinal)
            : Localize("admin.unmute.done", "Unmuted the account of '{target}'.")
                .Replace("{target}", target, StringComparison.Ordinal);
        return Result<AdminResult>.Ok(new AdminResult(message, values));
    }
}

/// <summary>Lifts a mute from an account.</summary>
internal sealed class UnmuteCommand : MuteCommand
{
    public UnmuteCommand(
        AdminPlayers players,
        ModerationCache? moderation = null,
        IPersistenceStoreFactory? store = null,
        TimeProvider? timeProvider = null,
        ContentHost? content = null
    )
        : base(players, moderation, store, timeProvider, muted: false, content) { }
}
