using CryBits.Persistence;
using CryBits.Persistence.Models;
using CryBits.Networking.Messages;
using CryBits.Server.Persistence;

namespace CryBits.Server.Auth;

/// <summary>Creates accounts. It runs off the tick.</summary>
public interface IRegistrationService
{
    /// <summary>Creates an account.</summary>
    /// <param name="username">The account name as typed.</param>
    /// <param name="password">The password; it is hashed and never stored or logged.</param>
    /// <param name="address">Where the request comes from, or <see langword="null"/> when unknown.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns><see cref="AccountError.None"/>, or why the account was refused.</returns>
    Task<AccountError> RegisterAsync(
        string username,
        string password,
        string? address = null,
        CancellationToken cancellationToken = default);
}

/// <summary>Open registration, limited to a number of attempts per minute for the whole server.</summary>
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

    /// <summary>Creates the service.</summary>
    /// <param name="storeFactory">The persistence scope factory.</param>
    /// <param name="passwordHasher">The password hasher.</param>
    /// <param name="open">Whether new accounts are accepted.</param>
    /// <param name="timeProvider">The clock, or <see langword="null"/> for the system clock.</param>
    public RegistrationService(
        IPersistenceStoreFactory storeFactory,
        IPasswordHasher passwordHasher,
        bool open = true,
        TimeProvider? timeProvider = null)
    {
        _storeFactory = storeFactory ?? throw new ArgumentNullException(nameof(storeFactory));
        _passwordHasher = passwordHasher ?? throw new ArgumentNullException(nameof(passwordHasher));
        _open = open;
        _time = timeProvider ?? TimeProvider.System;
        _limiter = new AttemptLimiter(AttemptsPerMinute, TimeSpan.FromMinutes(1), _time);
        _addressLimiter = new AttemptLimiter(AttemptsPerAddressPerMinute, TimeSpan.FromMinutes(1), _time);
    }

    /// <inheritdoc />
    public async Task<AccountError> RegisterAsync(
        string username,
        string password,
        string? address = null,
        CancellationToken cancellationToken = default)
    {
        if (!_open)
        {
            return AccountError.RegistrationClosed;
        }

        var name = username?.Trim() ?? string.Empty;
        if (!NameRules.IsValidUsername(name))
        {
            return AccountError.InvalidName;
        }

        if (password is null || !NameRules.IsValidPassword(password))
        {
            return AccountError.InvalidPassword;
        }

        // The address is checked first, so one address cannot use up what the whole server accepts.
        if ((address is not null && !_addressLimiter.TryTake(address)) || !_limiter.TryTake(string.Empty))
        {
            return AccountError.TooManyAttempts;
        }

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
            now);

        await using var scope = await _storeFactory.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var stored = await scope.Accounts.CreateAsync(account, cancellationToken).ConfigureAwait(false);
        return stored.IsSuccess ? AccountError.None
            : stored.Error.Code == PersistenceErrors.Duplicate ? AccountError.NameTaken
            : AccountError.Internal;
    }
}
