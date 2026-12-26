using CryBits.Server.Auth;
using CryBits.Server.Persistence;
using System.Globalization;
using CryBits.Core.Results;
using CryBits.Persistence;
using CryBits.Persistence.Models;

namespace CryBits.Server.Admin;

/// <summary>Silences an account, or lifts the mute.</summary>
internal sealed class MuteCommand : AdminCommandHandler
{
    private readonly AdminPlayers _players;
    private readonly ModerationCache? _moderation;
    private readonly IPersistenceStoreFactory? _store;
    private readonly TimeProvider _timeProvider;
    private readonly bool _muted;

    public MuteCommand(
        AdminPlayers players, ModerationCache? moderation, IPersistenceStoreFactory? store, TimeProvider timeProvider, bool muted)
    {
        _players = players;
        _moderation = moderation;
        _store = store;
        _timeProvider = timeProvider;
        _muted = muted;
    }

    public override string Name => _muted ? "mute" : "unmute";

    public override AdminPermission Permission => AdminPermission.Mute;

    public override Task<Result<AdminResult>> RunAsync(AdminCommand command, CancellationToken cancellationToken) =>
        MuteAsync(command, _muted, cancellationToken);

    private async Task<Result<AdminResult>> MuteAsync(
        AdminCommand command,
        bool muted,
        CancellationToken cancellationToken)
    {
        if (command.Arguments.Count != 1 || string.IsNullOrWhiteSpace(command.Arguments[0]))
        {
            return Result<AdminResult>.Fail(
                AdminErrors.InvalidArgumentsError(muted ? "Usage: mute <player>." : "Usage: unmute <player>."));
        }

        if (_moderation is null)
        {
            return Result<AdminResult>.Fail(
                AdminErrors.UnavailableError("Moderation state is not configured."));
        }

        // An online character name first, as for kick; otherwise an account name, so a mute can be lifted
        // or applied while the player is away.
        var target = command.Arguments[0].Trim();
        var accountId = _players.FindOnlineAccountId(target)
            ?? (await _players.FindAccountAsync(target, cancellationToken).ConfigureAwait(false))?.Id;
        if (accountId is not { } id)
        {
            return Result<AdminResult>.Fail(
                AdminErrors.NotFoundError($"No online player or account matches '{target}'."));
        }

        var ranked = await _players.CheckRankAsync(command, new BanTarget(BanKind.Account, id.ToString("D")), cancellationToken)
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
                    AdminErrors.PersistenceFailedError($"The account could not be read: {account.Error.Code}."));
            }

            wasMuted |= (account.Value.Status & AccountStatusPolicy.Muted) != 0;
            var status = muted
                ? (short)(account.Value.Status | AccountStatusPolicy.Muted)
                : (short)(account.Value.Status & ~AccountStatusPolicy.Muted);
            if (status != account.Value.Status)
            {
                var stored = await scope.Accounts
                    .UpdateAsync(
                        account.Value with { Status = status, UpdatedAt = _timeProvider.GetUtcNow() },
                        account.Value.Version,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (stored.IsFailure)
                {
                    return Result<AdminResult>.Fail(
                        AdminErrors.PersistenceFailedError($"The mute could not be stored: {stored.Error.Code}."));
                }
            }
        }

        if (muted)
        {
            _moderation.Mute(id);
        }
        else
        {
            _moderation.Unmute(id);
            if (!wasMuted)
            {
                return Result<AdminResult>.Fail(AdminErrors.NotFoundError($"'{target}' is not muted."));
            }
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["target"] = target,
            ["account"] = id.ToString("D"),
            ["muted"] = muted.ToString(CultureInfo.InvariantCulture),
        };
        return Result<AdminResult>.Ok(
            new AdminResult((muted ? "Muted " : "Unmuted ") + $"the account of '{target}'.", values));
    }
}
