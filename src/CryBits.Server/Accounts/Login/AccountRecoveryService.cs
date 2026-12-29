using System.Collections.Immutable;
using CryBits.Core.Results;
using CryBits.Networking.Messages;
using CryBits.Persistence.Records;
using CryBits.Server.Accounts.Characters;
using CryBits.Server.Saving;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CryBits.Server.Accounts.Login;

/// <summary>
/// Stable account recovery failure codes.
/// </summary>
/// <remarks>
/// A wrong recovery code and an unknown account share <see cref="InvalidRecoveryCode"/>. A wrong or
/// already-used reset token shares <see cref="InvalidResetToken"/>; an expired token is reported
/// separately only after the token itself matched. No code or message contains a password, token or
/// recovery code.
/// </remarks>
public static class RecoveryErrors
{
    /// <summary>The request is malformed.</summary>
    public const string InvalidRequest = "recovery.invalid_request";

    /// <summary>The recovery code does not match an account.</summary>
    public const string InvalidRecoveryCode = "recovery.invalid_code";

    /// <summary>The reset token is unknown, wrong or already used.</summary>
    public const string InvalidResetToken = "recovery.invalid_token";

    /// <summary>The reset token matched but its lifetime has passed.</summary>
    public const string ResetTokenExpired = "recovery.expired_token";

    /// <summary>The new password fails the password rules.</summary>
    public const string InvalidPassword = "recovery.invalid_password";

    /// <summary>The current password or recovery token did not confirm the account.</summary>
    public const string InvalidCurrentPassword = "recovery.invalid_current_password";

    /// <summary>Too many attempts were made from this account, name or address.</summary>
    public const string TooManyAttempts = "recovery.too_many_attempts";

    /// <summary>The account named by an administrative request does not exist.</summary>
    public const string AccountNotFound = "recovery.account_not_found";

    /// <summary>Durable storage failed.</summary>
    public const string PersistenceFailed = "recovery.persistence_failed";

    /// <summary>Creates a failure carrying a stable recovery code.</summary>
    /// <param name="code">One of the constants on this type.</param>
    /// <param name="message">The human-readable detail.</param>
    /// <returns>The error.</returns>
    public static Error Error(string code, string message) => new(code, message);

    /// <summary>Creates an invalid-request failure.</summary>
    /// <param name="message">The human-readable detail.</param>
    /// <returns>The error.</returns>
    public static Error InvalidRequestError(string message) => new(InvalidRequest, message);

    /// <summary>Creates an invalid-recovery-code failure.</summary>
    /// <returns>The error.</returns>
    public static Error InvalidRecoveryCodeError() => new(InvalidRecoveryCode, "The recovery code is not valid.");

    /// <summary>Creates an invalid-reset-token failure.</summary>
    /// <returns>The error.</returns>
    public static Error InvalidResetTokenError() =>
        new(InvalidResetToken, "The reset token is not valid or was already used.");

    /// <summary>Creates an expired-reset-token failure.</summary>
    /// <returns>The error.</returns>
    public static Error ResetTokenExpiredError() => new(ResetTokenExpired, "The reset token has expired.");

    /// <summary>Creates an invalid-password failure.</summary>
    /// <returns>The error.</returns>
    public static Error InvalidPasswordError() => new(InvalidPassword, "The password must have 8 to 128 characters.");

    /// <summary>Creates an invalid-current-password failure.</summary>
    /// <returns>The error.</returns>
    public static Error InvalidCurrentPasswordError() =>
        new(InvalidCurrentPassword, "The current password is not correct.");

    /// <summary>Creates a too-many-attempts failure.</summary>
    /// <returns>The error.</returns>
    public static Error TooManyAttemptsError() =>
        new(TooManyAttempts, "Too many attempts. Wait a minute and try again.");

    /// <summary>Creates an account-not-found failure.</summary>
    /// <returns>The error.</returns>
    public static Error AccountNotFoundError() => new(AccountNotFound, "The account does not exist.");

    /// <summary>Creates a persistence failure.</summary>
    /// <param name="error">The persistence failure.</param>
    /// <returns>The error.</returns>
    public static Error PersistenceFailedError(Error error) =>
        new(PersistenceFailed, $"Durable storage failed: {error.Code}.");
}

/// <summary>
/// The outcome of a password reset request.
/// </summary>
/// <param name="ResetToken">The single-use reset token.</param>
/// <param name="NewRecoveryCode">The rotated recovery code, returned once because the old one was consumed.</param>
public sealed record PasswordResetRequestResult(string ResetToken, string NewRecoveryCode)
{
    /// <inheritdoc />
    public override string ToString() => $"{nameof(PasswordResetRequestResult)}(ResetToken=***, NewRecoveryCode=***)";
}

/// <summary>An administrative reset token and its expiry.</summary>
/// <param name="ResetToken">The single-use reset token.</param>
/// <param name="ExpiresAt">When the token expires.</param>
public sealed record IssuedResetToken(string ResetToken, DateTimeOffset ExpiresAt)
{
    /// <inheritdoc />
    public override string ToString() => $"{nameof(IssuedResetToken)}(ResetToken=***, ExpiresAt={ExpiresAt:O})";
}

/// <summary>
/// Ends every session authenticated as an account after a credential or account change.
/// </summary>
/// <remarks>
/// The implementation must be non-blocking and safe to call from a session processing path: it requests
/// the disconnect and lets each session actor drain on its owner loop, so no database work runs on the
/// tick thread and no caller deadlocks on its own session gate. The credential version is the account
/// version after the change; sessions authenticated against an older version end, and an in-flight login
/// that authenticated against an older version is refused instead of being published after the change.
/// </remarks>
public interface IAccountSessionTerminator
{
    /// <summary>Requests that every session of the account at an older credential version stops.</summary>
    /// <param name="accountId">The account whose sessions must end.</param>
    /// <param name="credentialVersion">The account version after the credential change.</param>
    /// <returns>The number of sessions asked to close.</returns>
    int EndSessions(Guid accountId, long credentialVersion);
}

/// <summary>
/// Recovery, password change and account deletion.
/// </summary>
/// <remarks>
/// Every operation runs off the tick and opens its own persistence scope. Recovery codes and reset tokens
/// are verified in constant time against stored hashes and never logged. The service does not reveal
/// whether an account exists on the recovery path, and every attempt is rate limited before
/// hashing or database work.
/// </remarks>
public interface IAccountRecoveryService
{
    /// <summary>Requests a password reset by recovery code.</summary>
    /// <param name="username">The account name as typed.</param>
    /// <param name="recoveryCode">The typed recovery code.</param>
    /// <param name="address">Where the request comes from, or <see langword="null"/> when unknown.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The reset token and rotated recovery code, or a stable failure.</returns>
    Task<Result<PasswordResetRequestResult>> RequestPasswordResetAsync(
        string username,
        string recoveryCode,
        string? address = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>Sets a new password using a single-use reset token.</summary>
    /// <param name="username">The account name as typed.</param>
    /// <param name="resetToken">The reset token issued by a recovery or admin request.</param>
    /// <param name="newPassword">The new password.</param>
    /// <param name="address">Where the request comes from, or <see langword="null"/> when unknown.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>Success, or a stable failure.</returns>
    Task<Result> ResetPasswordAsync(
        string username,
        string resetToken,
        string newPassword,
        string? address = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>Changes the password of an authenticated account after proving the current password.</summary>
    /// <param name="accountId">The authenticated account.</param>
    /// <param name="currentPassword">The current password.</param>
    /// <param name="newPassword">The new password.</param>
    /// <param name="address">Where the request comes from, or <see langword="null"/> when unknown.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>Success, or a stable failure.</returns>
    Task<Result> ChangePasswordAsync(
        Guid accountId,
        string currentPassword,
        string newPassword,
        string? address = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>Deletes an authenticated account and its data after proving the current password.</summary>
    /// <param name="accountId">The authenticated account.</param>
    /// <param name="password">The current password.</param>
    /// <param name="address">Where the request comes from, or <see langword="null"/> when unknown.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>Success, or a stable failure.</returns>
    Task<Result> DeleteAccountAsync(
        Guid accountId,
        string password,
        string? address = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>Deletes an account and its data using a single-use reset token.</summary>
    /// <param name="username">The account name as typed.</param>
    /// <param name="resetToken">The reset token issued for the account.</param>
    /// <param name="address">Where the request comes from, or <see langword="null"/> when unknown.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>Success, or a stable failure.</returns>
    Task<Result> DeleteAccountWithTokenAsync(
        string username,
        string resetToken,
        string? address = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>Issues a single-use reset token for an administrator.</summary>
    /// <param name="username">The account name as typed.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The reset token and expiry, or a stable failure.</returns>
    Task<Result<IssuedResetToken>> IssueAdminResetTokenAsync(
        string username,
        CancellationToken cancellationToken = default
    );
}

/// <summary>
/// The default recovery service over the durable account repository.
/// </summary>
public sealed class AccountRecoveryService : IAccountRecoveryService
{
    /// <summary>How many reset requests one account name may make per minute.</summary>
    public const int MaxResetRequestsPerNamePerMinute = 5;

    /// <summary>How many reset requests one address may make per minute.</summary>
    public const int MaxResetRequestsPerAddressPerMinute = 10;

    /// <summary>How many reset token or confirmation attempts one name may make per minute.</summary>
    public const int MaxVerificationsPerNamePerMinute = 10;

    /// <summary>How many reset token or confirmation attempts one address may make per minute.</summary>
    public const int MaxVerificationsPerAddressPerMinute = 30;

    /// <summary>How many authenticated credential changes one account may make per minute.</summary>
    public const int MaxAccountActionsPerAccountPerMinute = 10;

    /// <summary>The largest accepted reset token or recovery code candidate before hashing.</summary>
    public const int MaxResetTokenLength = 128;

    /// <summary>The default reset token lifetime.</summary>
    public static readonly TimeSpan DefaultResetTokenLifetime = TimeSpan.FromMinutes(15);

    private readonly IPersistenceStoreFactory _storeFactory;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IAccountSessionTerminator? _sessions;
    private readonly TimeProvider _time;
    private readonly ILogger<AccountRecoveryService> _logger;
    private readonly DeletedCharacters? _deleted;
    private readonly TimeSpan _resetTokenLifetime;
    private readonly AttemptLimiter _requestNames;
    private readonly AttemptLimiter _requestAddresses;
    private readonly AttemptLimiter _verificationNames;
    private readonly AttemptLimiter _verificationAddresses;
    private readonly AttemptLimiter _accountActions;

    /// <summary>Creates the recovery service.</summary>
    /// <param name="storeFactory">The persistence scope factory.</param>
    /// <param name="passwordHasher">The password hasher used for passwords, recovery codes and reset tokens.</param>
    /// <param name="sessions">The session terminator, or <see langword="null"/> when no sessions exist.</param>
    /// <param name="timeProvider">The clock, or <see langword="null"/> for the system clock.</param>
    /// <param name="resetTokenLifetime">How long a reset token stays valid, or <see langword="null"/> for the default.</param>
    /// <param name="logger">The logger, or <see langword="null"/> for a null logger.</param>
    /// <param name="deletedCharacters">Where deletions are reported to the world, or <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The token lifetime is not positive.</exception>
    public AccountRecoveryService(
        IPersistenceStoreFactory storeFactory,
        IPasswordHasher passwordHasher,
        IAccountSessionTerminator? sessions = null,
        TimeProvider? timeProvider = null,
        TimeSpan? resetTokenLifetime = null,
        ILogger<AccountRecoveryService>? logger = null,
        DeletedCharacters? deletedCharacters = null
    )
    {
        _deleted = deletedCharacters;
        _storeFactory = storeFactory ?? throw new ArgumentNullException(nameof(storeFactory));
        _passwordHasher = passwordHasher ?? throw new ArgumentNullException(nameof(passwordHasher));
        _sessions = sessions;
        _time = timeProvider ?? TimeProvider.System;
        _resetTokenLifetime = resetTokenLifetime ?? DefaultResetTokenLifetime;
        if (_resetTokenLifetime <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(resetTokenLifetime),
                _resetTokenLifetime,
                "The reset token lifetime must be positive."
            );
        }

        _logger = logger ?? NullLogger<AccountRecoveryService>.Instance;
        _requestNames = new AttemptLimiter(MaxResetRequestsPerNamePerMinute, TimeSpan.FromMinutes(1), _time);
        _requestAddresses = new AttemptLimiter(MaxResetRequestsPerAddressPerMinute, TimeSpan.FromMinutes(1), _time);
        _verificationNames = new AttemptLimiter(MaxVerificationsPerNamePerMinute, TimeSpan.FromMinutes(1), _time);
        _verificationAddresses = new AttemptLimiter(
            MaxVerificationsPerAddressPerMinute,
            TimeSpan.FromMinutes(1),
            _time
        );
        _accountActions = new AttemptLimiter(MaxAccountActionsPerAccountPerMinute, TimeSpan.FromMinutes(1), _time);
    }

    /// <inheritdoc />
    public async Task<Result<PasswordResetRequestResult>> RequestPasswordResetAsync(
        string username,
        string recoveryCode,
        string? address = null,
        CancellationToken cancellationToken = default
    )
    {
        var name = username?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            return Result<PasswordResetRequestResult>.Fail(
                RecoveryErrors.InvalidRequestError("A username is required.")
            );
        }

        var normalizedName = NameRules.Normalize(name);
        if (!TryTakeRequestBudget(normalizedName, address))
        {
            return Result<PasswordResetRequestResult>.Fail(RecoveryErrors.TooManyAttemptsError());
        }

        if (normalizedName.Length > NameRules.MaxUsernameLength)
        {
            return Result<PasswordResetRequestResult>.Fail(RecoveryErrors.InvalidRecoveryCodeError());
        }

        var normalizedCode = RecoveryCodes.Normalize(recoveryCode);
        if (normalizedCode.Length != RecoveryCodes.CharacterCount)
        {
            return Result<PasswordResetRequestResult>.Fail(RecoveryErrors.InvalidRecoveryCodeError());
        }

        await using var scope = await _storeFactory.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var found = await scope
            .Accounts.FindByNormalizedUsernameAsync(normalizedName, cancellationToken)
            .ConfigureAwait(false);
        if (found.IsFailure)
        {
            if (found.Error.Code == PersistenceErrors.NotFound)
            {
                await _passwordHasher.VerifyDummyAsync(normalizedCode, cancellationToken).ConfigureAwait(false);
                return Result<PasswordResetRequestResult>.Fail(RecoveryErrors.InvalidRecoveryCodeError());
            }

            return Result<PasswordResetRequestResult>.Fail(RecoveryErrors.PersistenceFailedError(found.Error));
        }

        var account = found.Value;
        if (
            !await VerifySecretAsync(
                    account.RecoveryCodeHash,
                    account.RecoveryCodeScheme,
                    normalizedCode,
                    cancellationToken
                )
                .ConfigureAwait(false)
        )
        {
            return Result<PasswordResetRequestResult>.Fail(RecoveryErrors.InvalidRecoveryCodeError());
        }

        var newRecoveryCode = RecoveryCodes.Generate();
        var normalizedNewRecoveryCode = RecoveryCodes.Normalize(newRecoveryCode);
        var resetToken = RecoveryTokens.Generate();
        var now = _time.GetUtcNow();
        var expiresAt = now + _resetTokenLifetime;
        var updated = account
            .WithRecoveryCode(
                await _passwordHasher.HashAsync(normalizedNewRecoveryCode, cancellationToken).ConfigureAwait(false),
                _passwordHasher.Scheme
            )
            .WithPasswordResetToken(
                await _passwordHasher
                    .HashAsync(RecoveryTokens.Normalize(resetToken), cancellationToken)
                    .ConfigureAwait(false),
                _passwordHasher.Scheme,
                expiresAt
            ) with
        {
            UpdatedAt = now,
        };

        var stored = await scope
            .Accounts.UpdateAsync(updated, account.Version, cancellationToken)
            .ConfigureAwait(false);
        if (stored.IsFailure)
        {
            return Result<PasswordResetRequestResult>.Fail(RecoveryErrors.PersistenceFailedError(stored.Error));
        }

        _logger.LogInformation("Issued a recovery-code password reset for account {AccountId}.", account.Id);
        return Result<PasswordResetRequestResult>.Ok(new PasswordResetRequestResult(resetToken, newRecoveryCode));
    }

    /// <inheritdoc />
    public async Task<Result> ResetPasswordAsync(
        string username,
        string resetToken,
        string newPassword,
        string? address = null,
        CancellationToken cancellationToken = default
    )
    {
        var name = username?.Trim() ?? string.Empty;
        var token = RecoveryTokens.Normalize(resetToken);
        if (name.Length == 0 || token.Length == 0)
        {
            return Result.Fail(RecoveryErrors.InvalidRequestError("A username and reset token are required."));
        }

        if (token.Length > MaxResetTokenLength)
        {
            return Result.Fail(RecoveryErrors.InvalidResetTokenError());
        }

        if (!NameRules.IsValidPassword(newPassword))
        {
            return Result.Fail(RecoveryErrors.InvalidPasswordError());
        }

        var normalizedName = NameRules.Normalize(name);
        if (!TryTakeVerificationBudget(normalizedName, address))
        {
            return Result.Fail(RecoveryErrors.TooManyAttemptsError());
        }

        await using var scope = await _storeFactory.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var found = await scope
            .Accounts.FindByNormalizedUsernameAsync(normalizedName, cancellationToken)
            .ConfigureAwait(false);
        if (found.IsFailure)
        {
            if (found.Error.Code == PersistenceErrors.NotFound)
            {
                await _passwordHasher.VerifyDummyAsync(token, cancellationToken).ConfigureAwait(false);
                return Result.Fail(RecoveryErrors.InvalidResetTokenError());
            }

            return Result.Fail(RecoveryErrors.PersistenceFailedError(found.Error));
        }

        var account = found.Value;
        var verification = await VerifyResetTokenAsync(account, token, cancellationToken).ConfigureAwait(false);
        if (verification.IsFailure)
        {
            return verification;
        }

        var now = _time.GetUtcNow();
        var updated = account
            .WithPassword(
                await _passwordHasher.HashAsync(newPassword, cancellationToken).ConfigureAwait(false),
                _passwordHasher.Scheme,
                now
            )
            .WithoutPasswordResetToken();

        var stored = await scope
            .Accounts.UpdateAsync(updated, account.Version, cancellationToken)
            .ConfigureAwait(false);
        if (stored.IsFailure)
        {
            return stored.Error.Code is PersistenceErrors.Conflict or PersistenceErrors.NotFound
                ? Result.Fail(RecoveryErrors.InvalidResetTokenError())
                : Result.Fail(RecoveryErrors.PersistenceFailedError(stored.Error));
        }

        EndSessions(account.Id, stored.Value.Version);
        _logger.LogInformation("Completed a password reset for account {AccountId}.", account.Id);
        return Result.Ok();
    }

    /// <inheritdoc />
    public async Task<Result> ChangePasswordAsync(
        Guid accountId,
        string currentPassword,
        string newPassword,
        string? address = null,
        CancellationToken cancellationToken = default
    )
    {
        if (accountId == Guid.Empty || string.IsNullOrEmpty(currentPassword))
        {
            return Result.Fail(RecoveryErrors.InvalidRequestError("An account and current password are required."));
        }

        if (currentPassword.Length > NameRules.MaxPasswordLength)
        {
            return Result.Fail(RecoveryErrors.InvalidCurrentPasswordError());
        }

        if (!NameRules.IsValidPassword(newPassword))
        {
            return Result.Fail(RecoveryErrors.InvalidPasswordError());
        }

        if (!TryTakeAccountActionBudget(accountId, address))
        {
            return Result.Fail(RecoveryErrors.TooManyAttemptsError());
        }

        await using var scope = await _storeFactory.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var found = await scope.Accounts.GetAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (found.IsFailure)
        {
            return Result.Fail(
                found.Error.Code == PersistenceErrors.NotFound
                    ? RecoveryErrors.AccountNotFoundError()
                    : RecoveryErrors.PersistenceFailedError(found.Error)
            );
        }

        var account = found.Value;
        var verdict = await _passwordHasher
            .VerifyAsync(account.PasswordHash, currentPassword, cancellationToken)
            .ConfigureAwait(false);
        if (!verdict.Succeeded)
        {
            return Result.Fail(RecoveryErrors.InvalidCurrentPasswordError());
        }

        var now = _time.GetUtcNow();
        var updated = account
            .WithPassword(
                await _passwordHasher.HashAsync(newPassword, cancellationToken).ConfigureAwait(false),
                _passwordHasher.Scheme,
                now
            )
            .WithoutPasswordResetToken();
        var stored = await scope
            .Accounts.UpdateAsync(updated, account.Version, cancellationToken)
            .ConfigureAwait(false);
        if (stored.IsFailure)
        {
            return Result.Fail(RecoveryErrors.PersistenceFailedError(stored.Error));
        }

        EndSessions(account.Id, stored.Value.Version);
        _logger.LogInformation("Changed the password for account {AccountId}.", account.Id);
        return Result.Ok();
    }

    /// <inheritdoc />
    public async Task<Result> DeleteAccountAsync(
        Guid accountId,
        string password,
        string? address = null,
        CancellationToken cancellationToken = default
    )
    {
        if (accountId == Guid.Empty || string.IsNullOrEmpty(password))
        {
            return Result.Fail(RecoveryErrors.InvalidRequestError("An account and current password are required."));
        }

        if (password.Length > NameRules.MaxPasswordLength)
        {
            return Result.Fail(RecoveryErrors.InvalidCurrentPasswordError());
        }

        if (!TryTakeAccountActionBudget(accountId, address))
        {
            return Result.Fail(RecoveryErrors.TooManyAttemptsError());
        }

        await using var scope = await _storeFactory.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var found = await scope.Accounts.GetAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (found.IsFailure)
        {
            return Result.Fail(
                found.Error.Code == PersistenceErrors.NotFound
                    ? RecoveryErrors.AccountNotFoundError()
                    : RecoveryErrors.PersistenceFailedError(found.Error)
            );
        }

        var account = found.Value;
        var verdict = await _passwordHasher
            .VerifyAsync(account.PasswordHash, password, cancellationToken)
            .ConfigureAwait(false);
        if (!verdict.Succeeded)
        {
            return Result.Fail(RecoveryErrors.InvalidCurrentPasswordError());
        }

        var characters = await scope.Characters.ListByAccountAsync(account.Id, cancellationToken).ConfigureAwait(false);
        if (characters.IsFailure)
        {
            return Result.Fail(RecoveryErrors.PersistenceFailedError(characters.Error));
        }

        var deleted = await scope
            .Accounts.DeleteAsync(account.Id, account.Version, cancellationToken)
            .ConfigureAwait(false);
        if (deleted.IsFailure)
        {
            return Result.Fail(
                deleted.Error.Code switch
                {
                    PersistenceErrors.NotFound => RecoveryErrors.AccountNotFoundError(),
                    PersistenceErrors.Conflict => RecoveryErrors.InvalidCurrentPasswordError(),
                    _ => RecoveryErrors.PersistenceFailedError(deleted.Error),
                }
            );
        }

        ReportDeleted(characters.Value);
        EndSessions(account.Id, account.Version + 1);
        _logger.LogInformation("Deleted account {AccountId}.", account.Id);
        return Result.Ok();
    }

    /// <inheritdoc />
    public async Task<Result> DeleteAccountWithTokenAsync(
        string username,
        string resetToken,
        string? address = null,
        CancellationToken cancellationToken = default
    )
    {
        var name = username?.Trim() ?? string.Empty;
        var token = RecoveryTokens.Normalize(resetToken);
        if (name.Length == 0 || token.Length == 0)
        {
            return Result.Fail(RecoveryErrors.InvalidRequestError("A username and reset token are required."));
        }

        if (token.Length > MaxResetTokenLength)
        {
            return Result.Fail(RecoveryErrors.InvalidResetTokenError());
        }

        var normalizedName = NameRules.Normalize(name);
        if (!TryTakeVerificationBudget(normalizedName, address))
        {
            return Result.Fail(RecoveryErrors.TooManyAttemptsError());
        }

        await using var scope = await _storeFactory.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var found = await scope
            .Accounts.FindByNormalizedUsernameAsync(normalizedName, cancellationToken)
            .ConfigureAwait(false);
        if (found.IsFailure)
        {
            if (found.Error.Code == PersistenceErrors.NotFound)
            {
                await _passwordHasher.VerifyDummyAsync(token, cancellationToken).ConfigureAwait(false);
                return Result.Fail(RecoveryErrors.InvalidResetTokenError());
            }

            return Result.Fail(RecoveryErrors.PersistenceFailedError(found.Error));
        }

        var account = found.Value;
        var verification = await VerifyResetTokenAsync(account, token, cancellationToken).ConfigureAwait(false);
        if (verification.IsFailure)
        {
            return verification;
        }

        var characters = await scope.Characters.ListByAccountAsync(account.Id, cancellationToken).ConfigureAwait(false);
        if (characters.IsFailure)
        {
            return Result.Fail(RecoveryErrors.PersistenceFailedError(characters.Error));
        }

        var deleted = await scope
            .Accounts.DeleteAsync(account.Id, account.Version, cancellationToken)
            .ConfigureAwait(false);
        if (deleted.IsFailure)
        {
            return Result.Fail(
                deleted.Error.Code is PersistenceErrors.NotFound or PersistenceErrors.Conflict
                    ? RecoveryErrors.InvalidResetTokenError()
                    : RecoveryErrors.PersistenceFailedError(deleted.Error)
            );
        }

        ReportDeleted(characters.Value);
        EndSessions(account.Id, account.Version + 1);
        _logger.LogInformation("Deleted account {AccountId} with a reset token.", account.Id);
        return Result.Ok();
    }

    /// <inheritdoc />
    public async Task<Result<IssuedResetToken>> IssueAdminResetTokenAsync(
        string username,
        CancellationToken cancellationToken = default
    )
    {
        var name = username?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            return Result<IssuedResetToken>.Fail(RecoveryErrors.InvalidRequestError("A username is required."));
        }

        var normalizedName = NameRules.Normalize(name);
        await using var scope = await _storeFactory.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var found = await scope
            .Accounts.FindByNormalizedUsernameAsync(normalizedName, cancellationToken)
            .ConfigureAwait(false);
        if (found.IsFailure)
        {
            return Result<IssuedResetToken>.Fail(
                found.Error.Code == PersistenceErrors.NotFound
                    ? RecoveryErrors.AccountNotFoundError()
                    : RecoveryErrors.PersistenceFailedError(found.Error)
            );
        }

        var account = found.Value;
        var token = RecoveryTokens.Generate();
        var now = _time.GetUtcNow();
        var expiresAt = now + _resetTokenLifetime;
        var updated = account.WithPasswordResetToken(
            await _passwordHasher.HashAsync(RecoveryTokens.Normalize(token), cancellationToken).ConfigureAwait(false),
            _passwordHasher.Scheme,
            expiresAt
        ) with
        {
            UpdatedAt = now,
        };

        var stored = await scope
            .Accounts.UpdateAsync(updated, account.Version, cancellationToken)
            .ConfigureAwait(false);
        if (stored.IsFailure)
        {
            return Result<IssuedResetToken>.Fail(RecoveryErrors.PersistenceFailedError(stored.Error));
        }

        _logger.LogInformation("Issued an administrative password reset for account {AccountId}.", account.Id);
        return Result<IssuedResetToken>.Ok(new IssuedResetToken(token, expiresAt));
    }

    private async Task<Result> VerifyResetTokenAsync(
        AccountRecord account,
        string normalizedToken,
        CancellationToken cancellationToken
    )
    {
        if (
            !await VerifySecretAsync(
                    account.PasswordResetTokenHash,
                    account.PasswordResetTokenScheme,
                    normalizedToken,
                    cancellationToken
                )
                .ConfigureAwait(false)
        )
        {
            return Result.Fail(RecoveryErrors.InvalidResetTokenError());
        }

        if (account.PasswordResetTokenExpiresAt is not { } expiresAt || _time.GetUtcNow() >= expiresAt)
        {
            return Result.Fail(RecoveryErrors.ResetTokenExpiredError());
        }

        return Result.Ok();
    }

    private async Task<bool> VerifySecretAsync(
        string? hash,
        string? scheme,
        string candidate,
        CancellationToken cancellationToken
    )
    {
        if (
            string.IsNullOrEmpty(hash)
            || string.IsNullOrEmpty(scheme)
            || !string.Equals(scheme, _passwordHasher.Scheme, StringComparison.Ordinal)
        )
        {
            await _passwordHasher.VerifyDummyAsync(candidate, cancellationToken).ConfigureAwait(false);
            return false;
        }

        return (await _passwordHasher.VerifyAsync(hash, candidate, cancellationToken).ConfigureAwait(false)).Succeeded;
    }

    private bool TryTakeRequestBudget(string normalizedName, string? address)
    {
        var addressKey = AttemptLimiter.AddressKey(address);
        if (addressKey is not null && !_requestAddresses.TryTake(addressKey))
        {
            return false;
        }

        return _requestNames.TryTake(normalizedName);
    }

    private bool TryTakeVerificationBudget(string normalizedName, string? address)
    {
        var addressKey = AttemptLimiter.AddressKey(address);
        if (addressKey is not null && !_verificationAddresses.TryTake(addressKey))
        {
            return false;
        }

        return _verificationNames.TryTake(normalizedName);
    }

    private bool TryTakeAccountActionBudget(Guid accountId, string? address)
    {
        var addressKey = AttemptLimiter.AddressKey(address);
        if (addressKey is not null && !_verificationAddresses.TryTake(addressKey))
        {
            return false;
        }

        return _accountActions.TryTake(accountId.ToString("D"));
    }

    private void ReportDeleted(ImmutableArray<CharacterRecord> characters)
    {
        foreach (var character in characters)
        {
            _deleted?.Add(character.Id);
        }
    }

    private void EndSessions(Guid accountId, long credentialVersion)
    {
        var ended = _sessions?.EndSessions(accountId, credentialVersion) ?? 0;
        if (ended > 0)
        {
            _logger.LogInformation("Ended {SessionCount} session(s) for account {AccountId}.", ended, accountId);
        }
    }
}

/// <summary>Maps recovery failures to stable wire account errors.</summary>
public static class RecoveryErrorMapping
{
    /// <summary>Maps a recovery error to the wire account error.</summary>
    /// <param name="error">The recovery failure.</param>
    /// <returns>The wire error code.</returns>
    public static AccountError ToAccountError(Error error) =>
        error.Code switch
        {
            RecoveryErrors.InvalidRecoveryCode => AccountError.InvalidRecoveryCode,
            RecoveryErrors.InvalidResetToken => AccountError.InvalidResetToken,
            RecoveryErrors.ResetTokenExpired => AccountError.ResetTokenExpired,
            RecoveryErrors.InvalidPassword => AccountError.InvalidPassword,
            RecoveryErrors.InvalidCurrentPassword => AccountError.InvalidCurrentPassword,
            RecoveryErrors.TooManyAttempts => AccountError.TooManyAttempts,
            RecoveryErrors.AccountNotFound => AccountError.AccountNotFound,
            _ => AccountError.Internal,
        };
}
