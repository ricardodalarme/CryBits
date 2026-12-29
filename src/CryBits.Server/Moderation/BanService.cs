using CryBits.Core.Results;
using CryBits.Persistence.Records;
using CryBits.Server.Accounts.Login;
using CryBits.Server.Saving;

namespace CryBits.Server.Moderation;

/// <summary>The durable ban service over the persistence scope seam.</summary>
public sealed class BanService : IBanService
{
    private readonly IPersistenceStoreFactory _storeFactory;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the service.</summary>
    /// <param name="storeFactory">The persistence scope factory.</param>
    /// <param name="timeProvider">The clock, or <see langword="null"/> for the system clock.</param>
    /// <exception cref="ArgumentNullException"><paramref name="storeFactory"/> is <see langword="null"/>.</exception>
    public BanService(IPersistenceStoreFactory storeFactory, TimeProvider? timeProvider = null)
    {
        _storeFactory = storeFactory ?? throw new ArgumentNullException(nameof(storeFactory));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Normalizes a ban subject for lookup and storage.</summary>
    /// <param name="kind">The ban kind.</param>
    /// <param name="target">The raw subject key.</param>
    /// <returns>The normalized subject key.</returns>
    /// <exception cref="ArgumentException">The target is blank.</exception>
    /// <remarks>
    /// An address ban uses the same grouping key as the attempt limiters: IPv4-mapped IPv6 addresses map
    /// to their IPv4 form and a native IPv6 address collapses to its /64, so a ban written from any address
    /// in that range matches every login, sign-up, selection and active-session lookup for that range.
    /// </remarks>
    public static string Normalize(BanKind kind, string target)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            throw new ArgumentException("A ban target must not be blank.", nameof(target));
        }

        var trimmed = target.Trim();
        if (kind != BanKind.Address)
        {
            return trimmed;
        }

        var canonical = AttemptLimiter.AddressKey(trimmed) ?? trimmed;
        return canonical.ToLowerInvariant();
    }

    /// <summary>Returns the stored subject key for an account identity.</summary>
    /// <param name="accountId">The account identity.</param>
    /// <returns>The key stored in the ban table.</returns>
    /// <exception cref="ArgumentException">The identity is empty.</exception>
    public static string AccountTarget(Guid accountId) =>
        accountId == Guid.Empty
            ? throw new ArgumentException("An account identity must not be empty.", nameof(accountId))
            : accountId.ToString("D");

    /// <summary>Returns the stored subject key for a character identity.</summary>
    /// <param name="characterId">The character identity.</param>
    /// <returns>The key stored in the ban table.</returns>
    /// <exception cref="ArgumentException">The identity is empty.</exception>
    public static string CharacterTarget(Guid characterId) =>
        characterId == Guid.Empty
            ? throw new ArgumentException("A character identity must not be empty.", nameof(characterId))
            : characterId.ToString("D");

    /// <inheritdoc />
    public async Task<bool> IsAddressBannedAsync(string? address, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return false;
        }

        return await ExistsAsync(BanKind.Address, Normalize(BanKind.Address, address), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<bool> IsAccountBannedAsync(Guid accountId, CancellationToken cancellationToken = default) =>
        accountId == Guid.Empty
            ? Task.FromResult(false)
            : ExistsAsync(BanKind.Account, AccountTarget(accountId), cancellationToken);

    /// <inheritdoc />
    public Task<bool> IsCharacterBannedAsync(Guid characterId, CancellationToken cancellationToken = default) =>
        characterId == Guid.Empty
            ? Task.FromResult(false)
            : ExistsAsync(BanKind.Character, CharacterTarget(characterId), cancellationToken);

    /// <inheritdoc />
    public Task<Result<BanRecord>> BanAsync(
        BanKind kind,
        string target,
        string? reason,
        string bannedBy,
        CancellationToken cancellationToken = default
    ) => BanUntilAsync(kind, target, reason, bannedBy, null, cancellationToken);

    /// <inheritdoc />
    public async Task<Result<BanRecord>> BanUntilAsync(
        BanKind kind,
        string target,
        string? reason,
        string bannedBy,
        DateTimeOffset? expiresAt,
        CancellationToken cancellationToken = default
    )
    {
        var normalized = Normalize(kind, target);
        var cleanReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (cleanReason is not null && cleanReason.Length > BanRecord.MaxReasonLength)
        {
            cleanReason = cleanReason[..BanRecord.MaxReasonLength];
        }

        var cleanBy = string.IsNullOrWhiteSpace(bannedBy) ? "unknown" : bannedBy.Trim();
        if (cleanBy.Length > BanRecord.MaxTargetLength)
        {
            cleanBy = cleanBy[..BanRecord.MaxTargetLength];
        }

        var now = _timeProvider.GetUtcNow();
        var cleanExpires = expiresAt?.ToUniversalTime();
        if (cleanExpires is { } ends && ends <= now)
        {
            return Result<BanRecord>.Fail(BanErrors.InvalidTargetError("A ban must end after it starts."));
        }

        await using var scope = await _storeFactory.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var existing = await scope.Bans.GetAsync(kind, normalized, cancellationToken).ConfigureAwait(false);
        if (existing.IsSuccess)
        {
            if (existing.Value.ExpiresAt is { } oldExpires && oldExpires <= now)
            {
                await scope.Bans.DeleteAsync(kind, normalized, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                return existing;
            }
        }
        else if (existing.Error.Code != PersistenceErrors.NotFound)
        {
            return Result<BanRecord>.Fail(BanErrors.PersistenceFailedError(existing.Error));
        }

        var ban = new BanRecord(Guid.CreateVersion7(), kind, normalized, cleanReason, cleanBy, now, cleanExpires);
        var created = await scope.Bans.CreateAsync(ban, cancellationToken).ConfigureAwait(false);
        if (created.IsSuccess)
        {
            return created;
        }

        if (created.Error.Code == PersistenceErrors.Duplicate)
        {
            return await scope.Bans.GetAsync(kind, normalized, cancellationToken).ConfigureAwait(false);
        }

        return Result<BanRecord>.Fail(BanErrors.PersistenceFailedError(created.Error));
    }

    /// <inheritdoc />
    public async Task<Result> UnbanAsync(BanKind kind, string target, CancellationToken cancellationToken = default)
    {
        var normalized = Normalize(kind, target);
        await using var scope = await _storeFactory.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var deleted = await scope.Bans.DeleteAsync(kind, normalized, cancellationToken).ConfigureAwait(false);
        if (deleted.IsSuccess)
        {
            return Result.Ok();
        }

        return deleted.Error.Code == PersistenceErrors.NotFound
            ? Result.Fail(BanErrors.NotFoundError($"No {kind} ban exists for '{normalized}'."))
            : Result.Fail(BanErrors.PersistenceFailedError(deleted.Error));
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<BanRecord>>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = await _storeFactory.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var listed = await scope.Bans.ListAsync(cancellationToken).ConfigureAwait(false);
        return listed.IsSuccess
            ? Result<IReadOnlyList<BanRecord>>.Ok(listed.Value)
            : Result<IReadOnlyList<BanRecord>>.Fail(BanErrors.PersistenceFailedError(listed.Error));
    }

    private async Task<bool> ExistsAsync(BanKind kind, string target, CancellationToken cancellationToken)
    {
        await using var scope = await _storeFactory.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var found = await scope.Bans.GetAsync(kind, target, cancellationToken).ConfigureAwait(false);
        if (found.IsSuccess)
        {
            return found.Value.ExpiresAt is not { } expires || expires > _timeProvider.GetUtcNow();
        }

        // Fail closed: a storage error must not turn a banned subject into an allowed one. NotFound is the
        // only negative answer the repository can prove; every other failure is treated as banned.
        return found.Error.Code != PersistenceErrors.NotFound;
    }
}
