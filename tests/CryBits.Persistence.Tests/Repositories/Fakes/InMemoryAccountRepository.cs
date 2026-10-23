using CryBits.Core.Results;
using CryBits.Persistence.Models;
using CryBits.Persistence.Repositories;

namespace CryBits.Persistence.Tests.Repositories.Fakes;

/// <summary>An in-memory account repository used to test the contract without a database.</summary>
internal sealed class InMemoryAccountRepository : IAccountRepository
{
    private readonly Dictionary<Guid, AccountRecord> _accounts = [];
    private readonly Dictionary<string, Guid> _usernames = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public Task<Result<AccountRecord>> FindByNormalizedUsernameAsync(
        string usernameNormalized,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(
            _usernames.TryGetValue(usernameNormalized, out var id)
                ? Result<AccountRecord>.Ok(_accounts[id])
                : Result<AccountRecord>.Fail(
                    PersistenceErrors.NotFoundError($"No account has username '{usernameNormalized}'.")));
    }

    /// <inheritdoc />
    public Task<Result<AccountRecord>> GetAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(
            _accounts.TryGetValue(accountId, out var account)
                ? Result<AccountRecord>.Ok(account)
                : Result<AccountRecord>.Fail(
                    PersistenceErrors.NotFoundError($"No account has identity '{accountId}'.")));
    }

    /// <inheritdoc />
    public Task<Result<AccountRecord>> CreateAsync(
        AccountRecord account,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        cancellationToken.ThrowIfCancellationRequested();

        if (_accounts.ContainsKey(account.Id) || _usernames.ContainsKey(account.UsernameNormalized))
        {
            return Task.FromResult(
                Result<AccountRecord>.Fail(
                    PersistenceErrors.DuplicateError(
                        $"Username '{account.UsernameNormalized}' is already taken.")));
        }

        _accounts.Add(account.Id, account);
        _usernames.Add(account.UsernameNormalized, account.Id);
        return Task.FromResult(Result<AccountRecord>.Ok(account));
    }

    /// <inheritdoc />
    public Task<Result<AccountRecord>> UpdateAsync(
        AccountRecord account,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        cancellationToken.ThrowIfCancellationRequested();

        if (!_accounts.TryGetValue(account.Id, out var current))
        {
            return Task.FromResult(
                Result<AccountRecord>.Fail(
                    PersistenceErrors.NotFoundError($"No account has identity '{account.Id}'.")));
        }

        if (_usernames.TryGetValue(account.UsernameNormalized, out var holder) && holder != account.Id)
        {
            return Task.FromResult(
                Result<AccountRecord>.Fail(
                    PersistenceErrors.DuplicateError(
                        $"Username '{account.UsernameNormalized}' is already taken.")));
        }

        _usernames.Remove(current.UsernameNormalized);
        _usernames.Add(account.UsernameNormalized, account.Id);
        _accounts[account.Id] = account;
        return Task.FromResult(Result<AccountRecord>.Ok(account));
    }
}
