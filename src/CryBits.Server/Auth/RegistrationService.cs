using CryBits.Networking.Messages;
using CryBits.Persistence;
using CryBits.Persistence.Models;
using CryBits.Server.Admin;
using CryBits.Server.Persistence;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CryBits.Server.Auth;

/// <summary>The outcome of a sign-up request.</summary>
/// <param name="Error"><see cref="AccountError.None"/> on success, or why the account was refused.</param>
/// <param name="RecoveryCode">The one-time recovery code, returned only when the account was created.</param>
public readonly record struct RegistrationResult(AccountError Error, string? RecoveryCode)
{
    /// <summary>Whether the account was created.</summary>
    public bool Succeeded => Error == AccountError.None;

    /// <summary>Creates a successful result carrying the one-time recovery code.</summary>
    /// <param name="recoveryCode">The plaintext recovery code shown once to the player.</param>
    /// <returns>The result.</returns>
    public static RegistrationResult Success(string recoveryCode) => new(AccountError.None, recoveryCode);

    /// <summary>Creates a refusal.</summary>
    /// <param name="error">Why the account was refused.</param>
    /// <returns>The result.</returns>
    public static RegistrationResult Failed(AccountError error) => new(error, null);

    /// <inheritdoc />
    public override string ToString() => Succeeded
        ? $"{nameof(RegistrationResult)}(Succeeded, {nameof(RecoveryCode)}=***)"
        : $"{nameof(RegistrationResult)}({Error})";
}

/// <summary>Creates accounts. It runs off the tick.</summary>
public interface IRegistrationService
{
    /// <summary>Creates an account.</summary>
    /// <param name="username">The account name as typed.</param>
    /// <param name="password">The password; it is hashed and never stored or logged.</param>
    /// <param name="address">Where the request comes from, or <see langword="null"/> when unknown.</param>
    /// <param name="email">An optional recovery email address, or blank for none.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The outcome, including the one-time recovery code on success.</returns>
    Task<RegistrationResult> RegisterAsync(
        string username,
        string password,
        string? address = null,
        string? email = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Account creation on an open or closed server.
/// </summary>
/// <remarks>
/// Every attempt is counted before any password hashing or name lookup, so one address cannot spend the
/// whole server's budget. A closed server refuses before any work is done.
/// </remarks>
public sealed class RegistrationService : IRegistrationService
{
    /// <summary>How many registrations the server accepts per minute.</summary>
    public const int AttemptsPerMinute = 30;

    /// <summary>How many registrations one address may send per minute.</summary>
    public const int AttemptsPerAddressPerMinute = 10;

    private readonly IPersistenceStoreFactory _storeFactory;
    private readonly IPasswordHasher _passwordHasher;
    private readonly TimeProvider _time;
    private readonly bool _open;
    private readonly AttemptLimiter _limiter;
    private readonly AttemptLimiter _addressLimiter;
    private readonly IBanService? _bans;
    private readonly ILogger<RegistrationService> _logger;

    /// <summary>Creates the service.</summary>
    /// <param name="storeFactory">The persistence scope factory.</param>
    /// <param name="passwordHasher">The password hasher.</param>
    /// <param name="open">Whether new accounts are accepted.</param>
    /// <param name="timeProvider">The clock, or <see langword="null"/> for the system clock.</param>
    /// <param name="logger">The logger, or <see langword="null"/> for a null logger.</param>
    /// <param name="bans">The persistent ban checker, or <see langword="null"/> when bans are not enforced.</param>
    public RegistrationService(
        IPersistenceStoreFactory storeFactory,
        IPasswordHasher passwordHasher,
        bool open = true,
        TimeProvider? timeProvider = null,
        ILogger<RegistrationService>? logger = null,
        IBanService? bans = null)
    {
        _storeFactory = storeFactory ?? throw new ArgumentNullException(nameof(storeFactory));
        _passwordHasher = passwordHasher ?? throw new ArgumentNullException(nameof(passwordHasher));
        _open = open;
        _time = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger<RegistrationService>.Instance;
        _bans = bans;
        _limiter = new AttemptLimiter(AttemptsPerMinute, TimeSpan.FromMinutes(1), _time);
        _addressLimiter = new AttemptLimiter(AttemptsPerAddressPerMinute, TimeSpan.FromMinutes(1), _time);
    }

    /// <inheritdoc />
    public async Task<RegistrationResult> RegisterAsync(
        string username,
        string password,
        string? address = null,
        string? email = null,
        CancellationToken cancellationToken = default)
    {
        if (!_open)
        {
            return RegistrationResult.Failed(AccountError.RegistrationClosed);
        }

        // Count before validation, hashing or a database lookup. The server-wide budget
        // is checked first, so a refused request does not consume the address's budget. A banned address
        // still spends its budget, so it cannot issue unbounded ban lookups either.
        var addressKey = address is null ? null : AttemptLimiter.AddressKey(address);
        if (!_limiter.TryTake(string.Empty)
            || (addressKey is not null && !_addressLimiter.TryTake(addressKey)))
        {
            return RegistrationResult.Failed(AccountError.TooManyAttempts);
        }

        if (_bans is not null && await _bans.IsAddressBannedAsync(address, cancellationToken).ConfigureAwait(false))
        {
            return RegistrationResult.Failed(AccountError.RegistrationClosed);
        }

        var name = username?.Trim() ?? string.Empty;
        var nameError = NameRules.ValidateUsername(name);
        if (nameError != AccountError.None)
        {
            return RegistrationResult.Failed(nameError);
        }

        if (password is null || !NameRules.IsValidPassword(password))
        {
            return RegistrationResult.Failed(AccountError.InvalidPassword);
        }

        string? normalizedEmail = null;
        if (!string.IsNullOrWhiteSpace(email))
        {
            normalizedEmail = email.Trim();
            if (!IsValidEmail(normalizedEmail))
            {
                return RegistrationResult.Failed(AccountError.InvalidEmail);
            }
        }

        var recoveryCode = RecoveryCodes.Generate();
        var canonicalRecoveryCode = RecoveryCodes.Normalize(recoveryCode);
        var now = _time.GetUtcNow();
        var account = new AccountRecord(
            Guid.CreateVersion7(),
            NameRules.Normalize(name),
            name,
            await _passwordHasher.HashAsync(password, cancellationToken).ConfigureAwait(false),
            _passwordHasher.Scheme,
            Access: 0,
            AccountStatusPolicy.Active,
            Version: 0,
            now,
            now,
            await _passwordHasher.HashAsync(canonicalRecoveryCode, cancellationToken).ConfigureAwait(false),
            _passwordHasher.Scheme,
            Email: normalizedEmail);

        await using var scope = await _storeFactory.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var stored = await scope.Accounts.CreateAsync(account, cancellationToken).ConfigureAwait(false);
        if (stored.IsSuccess)
        {
            _logger.LogInformation("Created account {AccountId}.", account.Id);
            return RegistrationResult.Success(recoveryCode);
        }

        if (stored.Error.Code == PersistenceErrors.Duplicate)
        {
            return RegistrationResult.Failed(AccountError.NameTaken);
        }

        _logger.LogWarning("Account creation failed with {ErrorCode}.", stored.Error.Code);
        return RegistrationResult.Failed(AccountError.Internal);
    }

    private static bool IsValidEmail(string email)
    {
        if (email.Length > AccountRecord.MaxEmailLength)
        {
            return false;
        }

        var at = email.IndexOf('@');
        return at > 0
            && at == email.LastIndexOf('@')
            && at < email.Length - 1
            && email.Contains('.', StringComparison.Ordinal)
            && !email.Any(static character => char.IsWhiteSpace(character) || char.IsControl(character));
    }
}
