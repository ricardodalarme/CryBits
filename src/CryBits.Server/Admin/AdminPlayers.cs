using CryBits.Server.Persistence;
using System.Net;
using CryBits.Core.Results;
using CryBits.Persistence;
using CryBits.Persistence.Models;
using CryBits.Server.Auth;
using CryBits.Server.Sessions;

namespace CryBits.Server.Admin;

/// <summary>Who an administrative command means, and whether the requester may act on them.</summary>
internal sealed class AdminPlayers
{
    private readonly ISessionManager _sessions;
    private readonly IPersistenceStoreFactory? _store;

    public AdminPlayers(ISessionManager sessions, IPersistenceStoreFactory? store)
    {
        _sessions = sessions;
        _store = store;
    }

    /// <summary>Refuses a command against someone of an equal or higher role than the requester.</summary>
    public Result CheckRank(AdminCommand command, Guid targetAccountId, AdminRole targetRole)
    {
        var role = AdminPermissions.RoleFor(command.AccessLevel);
        return command.RequestedBy == HostAdminAuthorization.HostRequester
            || role == AdminRole.Owner
            || targetAccountId == command.RequesterAccountId
            || role > targetRole
            ? Result.Ok()
            : Result.Fail(new Error(
                AdminErrors.Unauthorized,
                $"The requester is not allowed to run '{command.Name}' on a player of an equal or higher role."));
    }

    /// <summary>Checks rank against everyone a ban or mute target covers, online or stored.</summary>
    public async Task<Result> CheckRankAsync(
        AdminCommand command,
        BanTarget target,
        CancellationToken cancellationToken)
    {
        if (command.RequestedBy == HostAdminAuthorization.HostRequester)
        {
            return Result.Ok();
        }

        foreach (var actor in _sessions.Sessions)
        {
            if (!Covers(target, actor))
            {
                continue;
            }

            var online = CheckRank(command, actor.AccountId, AdminPermissions.RoleFor(actor.AccessLevel));
            if (online.IsFailure)
            {
                return online;
            }
        }

        if (_store is null || target.Kind == BanKind.Address)
        {
            return Result.Ok();
        }

        await using var scope = await _store.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var accountId = ParseTargetId(target.Key);
        if (target.Kind == BanKind.Character)
        {
            var character = await scope.Characters.GetAsync(accountId, cancellationToken).ConfigureAwait(false);
            if (character.IsFailure)
            {
                return character.Error.Code == PersistenceErrors.NotFound ? Result.Ok() : Result.Fail(character.Error);
            }

            accountId = character.Value.AccountId;
        }

        var account = await scope.Accounts.GetAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (account.IsFailure)
        {
            return account.Error.Code == PersistenceErrors.NotFound ? Result.Ok() : Result.Fail(account.Error);
        }

        return CheckRank(command, accountId, AdminPermissions.RoleFor(account.Value.Access));
    }

    private static bool Covers(BanTarget target, SessionActor actor) => target.Kind switch
    {
        BanKind.Account => actor.AccountId == ParseTargetId(target.Key),
        BanKind.Character => actor.CharacterId == ParseTargetId(target.Key),
        BanKind.Address => string.Equals(actor.RemoteAddress, target.Key, StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    public bool MatchesPlayer(SessionActor actor, string target, Guid? accountId)
    {
        var name = actor.Character?.Record.NameDisplay;
        if (!string.IsNullOrEmpty(name) && string.Equals(name, target, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return accountId is { } id && actor.AccountId == id;
    }

    public bool TryFindOnlineCharacter(string target, out Guid characterId)
    {
        foreach (var actor in _sessions.Sessions)
        {
            var name = actor.Character?.Record.NameDisplay;
            if (!string.IsNullOrEmpty(name)
                && string.Equals(name, target, StringComparison.OrdinalIgnoreCase)
                && actor.CharacterId != Guid.Empty)
            {
                characterId = actor.CharacterId;
                return true;
            }
        }

        characterId = Guid.Empty;
        return false;
    }

    public Guid? FindOnlineAccountId(string target)
    {
        foreach (var actor in _sessions.Sessions)
        {
            if (actor.AccountId == Guid.Empty)
            {
                continue;
            }

            var name = actor.Character?.Record.NameDisplay;
            if (!string.IsNullOrEmpty(name) && string.Equals(name, target, StringComparison.OrdinalIgnoreCase))
            {
                return actor.AccountId;
            }
        }

        return null;
    }

    public async Task<AccountRecord?> FindAccountAsync(string username, CancellationToken cancellationToken)
    {
        if (_store is null || string.IsNullOrWhiteSpace(username))
        {
            return null;
        }

        var normalized = NameRules.Normalize(username);
        await using var scope = await _store.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var found = await scope.Accounts
            .FindByNormalizedUsernameAsync(normalized, cancellationToken)
            .ConfigureAwait(false);
        return found.IsSuccess ? found.Value : null;
    }

    public async Task<Result<BanTarget>> ResolveBanTargetAsync(
        string raw,
        CancellationToken cancellationToken)
    {
        var (forcedKind, value) = SplitKind(raw);
        if (value.Length == 0)
        {
            return Result<BanTarget>.Fail(AdminErrors.InvalidArgumentsError("A ban target is required."));
        }

        if (forcedKind == BanKind.Address || (forcedKind is null && IPAddress.TryParse(value, out _)))
        {
            return Result<BanTarget>.Ok(new BanTarget(BanKind.Address, BanService.Normalize(BanKind.Address, value)));
        }

        if (forcedKind == BanKind.Character)
        {
            if (TryFindOnlineCharacter(value, out var characterId))
            {
                return Result<BanTarget>.Ok(new BanTarget(BanKind.Character, characterId.ToString("D")));
            }

            if (Guid.TryParse(value, out var parsedCharacter) && parsedCharacter != Guid.Empty)
            {
                return Result<BanTarget>.Ok(new BanTarget(BanKind.Character, parsedCharacter.ToString("D")));
            }

            return Result<BanTarget>.Fail(
                AdminErrors.NotFoundError($"No character matches '{value}'."));
        }

        // Unprefixed, an online character name wins, as for kick: it is the name players see. "account:"
        // names an account only.
        if (forcedKind is null && FindOnlineAccountId(value) is { } online)
        {
            return Result<BanTarget>.Ok(new BanTarget(BanKind.Account, online.ToString("D")));
        }

        if (forcedKind is null or BanKind.Account)
        {
            if (forcedKind == BanKind.Account && Guid.TryParse(value, out var explicitId) && explicitId != Guid.Empty)
            {
                return Result<BanTarget>.Ok(new BanTarget(BanKind.Account, explicitId.ToString("D")));
            }

            var account = await FindAccountAsync(value, cancellationToken).ConfigureAwait(false);
            if (account is not null)
            {
                return Result<BanTarget>.Ok(new BanTarget(BanKind.Account, account.Id.ToString("D")));
            }

            if (Guid.TryParse(value, out var guid) && guid != Guid.Empty)
            {
                return Result<BanTarget>.Ok(new BanTarget(BanKind.Account, guid.ToString("D")));
            }
        }

        return Result<BanTarget>.Fail(
            AdminErrors.NotFoundError($"No account, character or address matches '{value}'."));
    }

    public async Task<Result<BanTarget>> ResolveBanTargetForUnbanAsync(
        string raw,
        CancellationToken cancellationToken)
    {
        var (forcedKind, value) = SplitKind(raw);
        if (value.Length == 0)
        {
            return Result<BanTarget>.Fail(AdminErrors.InvalidArgumentsError("An unban target is required."));
        }

        if (forcedKind == BanKind.Address || (forcedKind is null && IPAddress.TryParse(value, out _)))
        {
            return Result<BanTarget>.Ok(new BanTarget(BanKind.Address, BanService.Normalize(BanKind.Address, value)));
        }

        if (forcedKind == BanKind.Character)
        {
            if (TryFindOnlineCharacter(value, out var characterId))
            {
                return Result<BanTarget>.Ok(new BanTarget(BanKind.Character, characterId.ToString("D")));
            }

            return Guid.TryParse(value, out var parsedCharacter) && parsedCharacter != Guid.Empty
                ? Result<BanTarget>.Ok(new BanTarget(BanKind.Character, parsedCharacter.ToString("D")))
                : Result<BanTarget>.Fail(AdminErrors.NotFoundError($"No character matches '{value}'."));
        }

        if (forcedKind == BanKind.Account && Guid.TryParse(value, out var explicitId) && explicitId != Guid.Empty)
        {
            return Result<BanTarget>.Ok(new BanTarget(BanKind.Account, explicitId.ToString("D")));
        }

        var account = await FindAccountAsync(value, cancellationToken).ConfigureAwait(false);
        if (account is not null)
        {
            return Result<BanTarget>.Ok(new BanTarget(BanKind.Account, account.Id.ToString("D")));
        }

        var online = FindOnlineAccountId(value);
        if (online is { } onlineAccount && onlineAccount != Guid.Empty)
        {
            return Result<BanTarget>.Ok(new BanTarget(BanKind.Account, onlineAccount.ToString("D")));
        }

        if (Guid.TryParse(value, out var guid) && guid != Guid.Empty)
        {
            return Result<BanTarget>.Ok(new BanTarget(BanKind.Account, guid.ToString("D")));
        }

        return Result<BanTarget>.Fail(
            AdminErrors.NotFoundError($"No account or address matches '{value}'."));
    }

    private static (BanKind? Kind, string Value) SplitKind(string raw)
    {
        var colon = raw.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0)
        {
            return (null, raw.Trim());
        }

        var prefix = raw[..colon];
        var value = raw[(colon + 1)..].Trim();
        if (prefix.Equals("account", StringComparison.OrdinalIgnoreCase))
        {
            return (BanKind.Account, value);
        }

        if (prefix.Equals("character", StringComparison.OrdinalIgnoreCase))
        {
            return (BanKind.Character, value);
        }

        if (prefix.Equals("address", StringComparison.OrdinalIgnoreCase))
        {
            return (BanKind.Address, value);
        }

        return (null, raw.Trim());
    }

    public static Guid ParseTargetId(string value) =>
        Guid.TryParse(value, out var parsed) ? parsed : Guid.Empty;
}

internal readonly record struct BanTarget(BanKind Kind, string Key);
