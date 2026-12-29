using CryBits.Core.Results;
using CryBits.Persistence.Records;
using CryBits.Persistence.Repositories;

namespace CryBits.Persistence.Tests.Repositories.Fakes;

/// <summary>An in-memory account repository used to test the contract without a database.</summary>
internal sealed class InMemoryAccountRepository : IAccountRepository
{
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, AccountRecord> _accounts = [];
    private readonly Dictionary<string, Guid> _usernames = [with(StringComparer.Ordinal)];

    /// <inheritdoc />
    public Task<Result<AccountRecord>> FindByNormalizedUsernameAsync(
        string usernameNormalized,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            return Task.FromResult(
                _usernames.TryGetValue(usernameNormalized, out var id)
                    ? Result<AccountRecord>.Ok(_accounts[id])
                    : Result<AccountRecord>.Fail(
                        PersistenceErrors.NotFoundError($"No account has username '{usernameNormalized}'.")
                    )
            );
        }
    }

    /// <inheritdoc />
    public Task<Result<AccountRecord>> GetAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            return Task.FromResult(
                _accounts.TryGetValue(accountId, out var account)
                    ? Result<AccountRecord>.Ok(account)
                    : Result<AccountRecord>.Fail(
                        PersistenceErrors.NotFoundError($"No account has identity '{accountId}'.")
                    )
            );
        }
    }

    /// <inheritdoc />
    public Task<Result<AccountRecord>> CreateAsync(AccountRecord account, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_accounts.ContainsKey(account.Id) || _usernames.ContainsKey(account.UsernameNormalized))
            {
                return Task.FromResult(
                    Result<AccountRecord>.Fail(
                        PersistenceErrors.DuplicateError($"Username '{account.UsernameNormalized}' is already taken.")
                    )
                );
            }

            _accounts.Add(account.Id, account);
            _usernames.Add(account.UsernameNormalized, account.Id);
            return Task.FromResult(Result<AccountRecord>.Ok(account));
        }
    }

    /// <inheritdoc />
    public Task<Result<AccountRecord>> UpdateAsync(
        AccountRecord account,
        long expectedVersion,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(account);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (expectedVersion < 0 || account.Version != expectedVersion)
            {
                return Task.FromResult(
                    Result<AccountRecord>.Fail(
                        PersistenceErrors.InvalidStateError("The account version must equal the expected version.")
                    )
                );
            }

            if (!_accounts.TryGetValue(account.Id, out var current))
            {
                return Task.FromResult(
                    Result<AccountRecord>.Fail(
                        PersistenceErrors.NotFoundError($"No account has identity '{account.Id}'.")
                    )
                );
            }

            if (_usernames.TryGetValue(account.UsernameNormalized, out var holder) && holder != account.Id)
            {
                return Task.FromResult(
                    Result<AccountRecord>.Fail(
                        PersistenceErrors.DuplicateError($"Username '{account.UsernameNormalized}' is already taken.")
                    )
                );
            }

            if (current.Version != expectedVersion)
            {
                return Task.FromResult(
                    Result<AccountRecord>.Fail(
                        PersistenceErrors.ConflictError(
                            $"Account '{account.Id}' is at version {current.Version}, not {expectedVersion}."
                        )
                    )
                );
            }

            var updated = account with { Version = checked(expectedVersion + 1) };
            _usernames.Remove(current.UsernameNormalized);
            _usernames.Add(updated.UsernameNormalized, updated.Id);
            _accounts[updated.Id] = updated;
            return Task.FromResult(Result<AccountRecord>.Ok(updated));
        }
    }

    /// <inheritdoc />
    public Task<Result> DeleteAsync(Guid accountId, long expectedVersion, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (expectedVersion < 0)
        {
            return Task.FromResult(
                Result.Fail(
                    PersistenceErrors.InvalidStateError(
                        $"Account '{accountId}' cannot be deleted at negative version {expectedVersion}."
                    )
                )
            );
        }

        lock (_gate)
        {
            if (!_accounts.TryGetValue(accountId, out var stored))
            {
                return Task.FromResult(
                    Result.Fail(PersistenceErrors.NotFoundError($"No account has identity '{accountId}'."))
                );
            }

            if (stored.Version != expectedVersion)
            {
                return Task.FromResult(
                    Result.Fail(
                        PersistenceErrors.ConflictError(
                            $"Account '{accountId}' is at version {stored.Version}, not {expectedVersion}."
                        )
                    )
                );
            }

            _accounts.Remove(accountId);
            _usernames.Remove(stored.UsernameNormalized);
            return Task.FromResult(Result.Ok());
        }
    }
}
