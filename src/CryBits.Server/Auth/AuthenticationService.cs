using CryBits.Core.Results;
using CryBits.Persistence;
using CryBits.Persistence.Models;
using CryBits.Server.Admin;
using CryBits.Server.Persistence;

namespace CryBits.Server.Auth;

/// <summary>
/// Stable authentication failure codes.
/// </summary>
/// <remarks>
/// Invalid username and invalid password deliberately share one code so a peer cannot enumerate
/// accounts. A disabled account is reported separately because the client needs a different message.
/// </remarks>
public static class AuthenticationErrors
{
    /// <summary>The credentials do not identify an active account.</summary>
    public const string InvalidCredentials = "auth.invalid_credentials";

    /// <summary>The account exists but is not active.</summary>
    public const string AccountDisabled = "auth.account_disabled";

    /// <summary>The account or its address is banned.</summary>
    public const string AccountBanned = "auth.account_banned";

    /// <summary>The request is malformed.</summary>
    public const string InvalidRequest = "auth.invalid_request";

    /// <summary>Durable storage failed during authentication.</summary>
    public const string PersistenceFailed = "auth.persistence_failed";

    /// <summary>Creates an invalid-credentials failure.</summary>
    public static Error InvalidCredentialsError() =>
        new(InvalidCredentials, "The username or password is incorrect.");

    /// <summary>Creates a disabled-account failure.</summary>
    public static Error AccountDisabledError() =>
        new(AccountDisabled, "The account is disabled.");

    /// <summary>Creates a banned-account failure.</summary>
    public static Error AccountBannedError() =>
        new(AccountBanned, "This account or address is banned.");

    /// <summary>Creates an invalid-request failure.</summary>
    /// <param name="message">The human-readable detail.</param>
    public static Error InvalidRequestError(string message) => new(InvalidRequest, message);

    /// <summary>Creates a persistence failure.</summary>
    /// <param name="error">The persistence failure.</param>
    public static Error PersistenceFailedError(Error error) =>
        new(PersistenceFailed, $"Durable storage failed: {error.Code}.");
}

/// <summary>
/// The outcome of a successful login.
/// </summary>
/// <param name="Account">The authenticated account, with the stored credential metadata.</param>
/// <param name="Rehashed">Whether the stored hash was upgraded during this login.</param>
public sealed record AuthenticatedAccount(AccountRecord Account, bool Rehashed);

/// <summary>
/// The authentication boundary.
/// </summary>
/// <remarks>
/// Verification runs off-tick. A successful login with outdated parameters upgrades the stored hash, so
/// an operator can raise the Argon2id cost without a bulk migration and without locking anyone out.
/// </remarks>
public interface IAuthenticationService
{
    /// <summary>Authenticates a username and password.</summary>
    /// <param name="username">The username as typed by the player.</param>
    /// <param name="password">The password as typed by the player.</param>
    /// <param name="address">Where the attempt comes from, or <see langword="null"/> when unknown.</param>
    /// <param name="cancellationToken">Cancels the database call and hashing.</param>
    /// <returns>The authenticated account, or a stable failure.</returns>
    Task<Result<AuthenticatedAccount>> AuthenticateAsync(
        string username,
        string password,
        string? address = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// The default Argon2id authentication service.
/// </summary>
/// <remarks>
/// Each attempt opens its own persistence scope and never runs on the simulation tick. A hash upgrade
/// that loses an optimistic race does not fail the login: the account still authenticated, and the next
/// login retries the upgrade.
/// </remarks>
public sealed class AuthenticationService : IAuthenticationService
{
    /// <summary>How many wrong passwords one name may take per minute.</summary>
    public const int MaxFailuresPerMinute = 10;

    /// <summary>How many wrong passwords one address may send per minute, over all names.</summary>
    public const int MaxFailuresPerAddressPerMinute = 30;

    private readonly IPersistenceStoreFactory _storeFactory;
    private readonly IPasswordHasher _passwordHasher;
    private readonly TimeProvider _timeProvider;
    private readonly AttemptLimiter _failures;
    private readonly AttemptLimiter _addressFailures;
    private readonly IBanService? _bans;

    /// <summary>Creates the service.</summary>
    /// <param name="storeFactory">The persistence scope factory.</param>
    /// <param name="passwordHasher">The password hasher implementation.</param>
    /// <param name="timeProvider">The clock, or <see langword="null"/> for the system clock.</param>
    /// <param name="bans">The persistent ban checker, or <see langword="null"/> when bans are not enforced.</param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    public AuthenticationService(
        IPersistenceStoreFactory storeFactory,
        IPasswordHasher passwordHasher,
        TimeProvider? timeProvider = null,
        IBanService? bans = null)
    {
        _storeFactory = storeFactory ?? throw new ArgumentNullException(nameof(storeFactory));
        _passwordHasher = passwordHasher ?? throw new ArgumentNullException(nameof(passwordHasher));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _bans = bans;
        _failures = new AttemptLimiter(MaxFailuresPerMinute, TimeSpan.FromMinutes(1), _timeProvider);
        _addressFailures = new AttemptLimiter(
            MaxFailuresPerAddressPerMinute, TimeSpan.FromMinutes(1), _timeProvider);
    }

    /// <inheritdoc />
    public async Task<Result<AuthenticatedAccount>> AuthenticateAsync(
        string username,
        string password,
        string? address = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
        {
            return Result<AuthenticatedAccount>.Fail(
                AuthenticationErrors.InvalidRequestError("A username and password are required."));
        }

        var normalized = NameRules.Normalize(username);

        // A locked name gets the same answer as a wrong password, whether or not it exists. Every attempt
        // is counted before it is checked and given back when it did not fail.
        var addressKey = address is null ? null : AttemptLimiter.AddressKey(address);
        if (normalized.Length > NameRules.MaxUsernameLength
            || password.Length > NameRules.MaxPasswordLength
            || (addressKey is not null && !_addressFailures.TryTake(addressKey))
            || !_failures.TryTake(normalized))
        {
            return Result<AuthenticatedAccount>.Fail(AuthenticationErrors.InvalidCredentialsError());
        }

        if (_bans is not null && await _bans.IsAddressBannedAsync(address, cancellationToken).ConfigureAwait(false))
        {
            Refund(normalized, addressKey);
            return Result<AuthenticatedAccount>.Fail(AuthenticationErrors.AccountBannedError());
        }

        await using var scope = await _storeFactory.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var found = await scope.Accounts
            .FindByNormalizedUsernameAsync(normalized, cancellationToken)
            .ConfigureAwait(false);

        if (found.IsFailure)
        {
            if (found.Error.Code == PersistenceErrors.NotFound)
            {
                // Perform the same work as a real verification so account existence is not observable
                // from response timing.
                await _passwordHasher.VerifyDummyAsync(password, cancellationToken).ConfigureAwait(false);
                return Result<AuthenticatedAccount>.Fail(AuthenticationErrors.InvalidCredentialsError());
            }

            Refund(normalized, addressKey);
            return Result<AuthenticatedAccount>.Fail(AuthenticationErrors.PersistenceFailedError(found.Error));
        }

        var account = found.Value;
        var verdict = await _passwordHasher
            .VerifyAsync(account.PasswordHash, password, cancellationToken)
            .ConfigureAwait(false);
        if (!verdict.Succeeded)
        {
            return Result<AuthenticatedAccount>.Fail(AuthenticationErrors.InvalidCredentialsError());
        }

        Refund(normalized, addressKey);

        // Status is only surfaced after the password is proven. A disabled account therefore cannot be
        // distinguished from a wrong password by a caller that does not know the credentials.
        if (_bans is not null
            && await _bans.IsAccountBannedAsync(account.Id, cancellationToken).ConfigureAwait(false))
        {
            return Result<AuthenticatedAccount>.Fail(AuthenticationErrors.AccountBannedError());
        }

        if (!AccountStatusPolicy.IsActive(account.Status))
        {
            return Result<AuthenticatedAccount>.Fail(AuthenticationErrors.AccountDisabledError());
        }

        if (!verdict.NeedsRehash)
        {
            return Result<AuthenticatedAccount>.Ok(new AuthenticatedAccount(account, false));
        }

        var upgraded = account with
        {
            PasswordHash = await _passwordHasher.HashAsync(password, cancellationToken).ConfigureAwait(false),
            PasswordScheme = _passwordHasher.Scheme,
            UpdatedAt = _timeProvider.GetUtcNow(),
        };

        var stored = await scope.Accounts
            .UpdateAsync(upgraded, account.Version, cancellationToken)
            .ConfigureAwait(false);

        return Result<AuthenticatedAccount>.Ok(
            new AuthenticatedAccount(stored.IsSuccess ? stored.Value : account, stored.IsSuccess));
    }

    private void Refund(string name, string? addressKey)
    {
        _failures.Refund(name);
        if (addressKey is not null)
        {
            _addressFailures.Refund(addressKey);
        }
    }
}

/// <summary>
/// The provider-defined account status policy.
/// </summary>
/// <remarks>
/// Status zero is an active account, and <see cref="Muted"/> is a chat mute that still permits a login.
/// Every other provider status (disabled, suspended, banned) refuses
/// the session before a character can be selected. The numeric values are deployment data, not protocol
/// codes.
/// </remarks>
public static class AccountStatusPolicy
{
    /// <summary>The active status value.</summary>
    public const short Active = 0;

    /// <summary>The status flag of an account whose chat is muted.</summary>
    public const short Muted = 0x100;

    /// <summary>Returns whether the status permits a login.</summary>
    /// <param name="status">The provider-defined status.</param>
    /// <returns><see langword="true"/> for <see cref="Active"/>, muted or not.</returns>
    public static bool IsActive(short status) => (status & ~Muted) == Active;
}
