using System.Text;

namespace CryBits.Persistence.Models;

/// <summary>
/// The durable account identity and credential metadata.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="UsernameNormalized"/> is the unique key used for login lookups; the display spelling is
/// kept separately so the account can show its original casing. <see cref="Version"/> is the
/// optimistic concurrency token: an update is expected to cite the version it read and the repository
/// stores <c>Version + 1</c>, so a stale credential or status write fails with
/// <c>persistence.conflict</c> instead of overwriting a newer row.
/// </para>
/// <para>
/// Password material is opaque here: <see cref="PasswordHash"/> and <see cref="PasswordScheme"/> are
/// produced and verified by the authentication boundary, never by the persistence layer. Both are
/// redacted from <see cref="ToString"/> so an accidental log line cannot leak credential material.
/// </para>
/// <para>
/// <see cref="RecoveryCodeHash"/> and <see cref="RecoveryCodeScheme"/> describe the optional one-time
/// recovery code. They are either both present or both absent, and the hash is stored in its canonical
/// normalized form so a typed code with different separators or casing verifies against it.
/// </para>
/// <para>
/// <see cref="PasswordResetTokenHash"/>, <see cref="PasswordResetTokenScheme"/> and
/// <see cref="PasswordResetTokenExpiresAt"/> describe the optional single-use password reset token.
/// The hash/scheme pair is both present or both absent, and a present token always has an expiry. The
/// token is cleared when it is consumed, so a used token no longer verifies.
/// </para>
/// </remarks>
public sealed record AccountRecord
{
    private const int MaxRecoveryCodeHashLength = 256;
    private const int MaxRecoveryCodeSchemeLength = 64;
    private const int MaxPasswordResetTokenHashLength = 256;
    private const int MaxPasswordResetTokenSchemeLength = 64;

    /// <summary>The largest accepted email address length.</summary>
    public const int MaxEmailLength = 254;

    private readonly Guid _id;
    private readonly string _usernameNormalized;
    private readonly string _usernameDisplay;
    private readonly string _passwordHash;
    private readonly string _passwordScheme;
    private readonly long _version;
    private readonly string? _recoveryCodeHash;
    private readonly string? _recoveryCodeScheme;
    private readonly string? _email;
    private readonly string? _passwordResetTokenHash;
    private readonly string? _passwordResetTokenScheme;
    private readonly DateTimeOffset? _passwordResetTokenExpiresAt;

    /// <summary>Creates an account record.</summary>
    /// <param name="Id">The account identity.</param>
    /// <param name="UsernameNormalized">The unique, normalized username used for lookups.</param>
    /// <param name="UsernameDisplay">The username spelling shown to the player.</param>
    /// <param name="PasswordHash">The password hash in the format named by <paramref name="PasswordScheme"/>.</param>
    /// <param name="PasswordScheme">The stable name of the password hashing scheme.</param>
    /// <param name="Access">The provider-defined access level flags.</param>
    /// <param name="Status">The provider-defined account status flags.</param>
    /// <param name="Version">The optimistic concurrency token.</param>
    /// <param name="CreatedAt">When the account was created.</param>
    /// <param name="UpdatedAt">When the account was last changed.</param>
    /// <param name="RecoveryCodeHash">The hash of the one-time recovery code, or <see langword="null"/> when none is stored.</param>
    /// <param name="RecoveryCodeScheme">The stable name of the hashing scheme for <paramref name="RecoveryCodeHash"/>, or <see langword="null"/>.</param>
    /// <param name="Email">The optional email address used for password recovery.</param>
    /// <param name="PasswordResetTokenHash">The hash of the single-use password reset token, or <see langword="null"/>.</param>
    /// <param name="PasswordResetTokenScheme">The stable name of the hashing scheme for <paramref name="PasswordResetTokenHash"/>, or <see langword="null"/>.</param>
    /// <param name="PasswordResetTokenExpiresAt">When the password reset token expires, or <see langword="null"/> when none is stored.</param>
    /// <exception cref="ArgumentException">A text field is empty, too long, or a paired secret is incomplete.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The version is negative.</exception>
    public AccountRecord(
        Guid Id,
        string UsernameNormalized,
        string UsernameDisplay,
        string PasswordHash,
        string PasswordScheme,
        short Access,
        short Status,
        long Version,
        DateTimeOffset CreatedAt,
        DateTimeOffset UpdatedAt,
        string? RecoveryCodeHash = null,
        string? RecoveryCodeScheme = null,
        string? Email = null,
        string? PasswordResetTokenHash = null,
        string? PasswordResetTokenScheme = null,
        DateTimeOffset? PasswordResetTokenExpiresAt = null)
    {
        _id = ModelValidation.RequireId(Id, nameof(Id));
        _usernameNormalized = ModelValidation.RequireText(UsernameNormalized, nameof(UsernameNormalized));
        _usernameDisplay = ModelValidation.RequireText(UsernameDisplay, nameof(UsernameDisplay));
        _passwordHash = ModelValidation.RequireText(PasswordHash, nameof(PasswordHash));
        _passwordScheme = ModelValidation.RequireText(PasswordScheme, nameof(PasswordScheme));
        _version = ValidateVersion(Version);
        _recoveryCodeHash = ModelValidation.OptionalText(
            RecoveryCodeHash,
            nameof(RecoveryCodeHash),
            MaxRecoveryCodeHashLength);
        _recoveryCodeScheme = ModelValidation.OptionalText(
            RecoveryCodeScheme,
            nameof(RecoveryCodeScheme),
            MaxRecoveryCodeSchemeLength);
        ValidateRecoveryPair(_recoveryCodeHash, _recoveryCodeScheme);
        _email = ModelValidation.OptionalText(Email, nameof(Email), MaxEmailLength);
        _passwordResetTokenHash = ModelValidation.OptionalText(
            PasswordResetTokenHash,
            nameof(PasswordResetTokenHash),
            MaxPasswordResetTokenHashLength);
        _passwordResetTokenScheme = ModelValidation.OptionalText(
            PasswordResetTokenScheme,
            nameof(PasswordResetTokenScheme),
            MaxPasswordResetTokenSchemeLength);
        _passwordResetTokenExpiresAt = PasswordResetTokenExpiresAt;
        ValidatePasswordResetToken(
            _passwordResetTokenHash,
            _passwordResetTokenScheme,
            _passwordResetTokenExpiresAt);
        this.Access = Access;
        this.Status = Status;
        this.CreatedAt = CreatedAt;
        this.UpdatedAt = UpdatedAt;
    }

    /// <summary>The account identity.</summary>
    /// <exception cref="ArgumentException">The identity is empty.</exception>
    public Guid Id
    {
        get => _id;
        init => _id = ModelValidation.RequireId(value, nameof(Id));
    }

    /// <summary>The unique, normalized username used for lookups.</summary>
    /// <exception cref="ArgumentException">The value is blank.</exception>
    public string UsernameNormalized
    {
        get => _usernameNormalized;
        init => _usernameNormalized = ModelValidation.RequireText(value, nameof(UsernameNormalized));
    }

    /// <summary>The username spelling shown to the player.</summary>
    /// <exception cref="ArgumentException">The value is blank.</exception>
    public string UsernameDisplay
    {
        get => _usernameDisplay;
        init => _usernameDisplay = ModelValidation.RequireText(value, nameof(UsernameDisplay));
    }

    /// <summary>The password hash in the format named by <see cref="PasswordScheme"/>.</summary>
    /// <exception cref="ArgumentException">The value is blank.</exception>
    public string PasswordHash
    {
        get => _passwordHash;
        init => _passwordHash = ModelValidation.RequireText(value, nameof(PasswordHash));
    }

    /// <summary>The stable name of the password hashing scheme.</summary>
    /// <exception cref="ArgumentException">The value is blank.</exception>
    public string PasswordScheme
    {
        get => _passwordScheme;
        init => _passwordScheme = ModelValidation.RequireText(value, nameof(PasswordScheme));
    }

    /// <summary>The provider-defined access level flags.</summary>
    public short Access { get; init; }

    /// <summary>The provider-defined account status flags.</summary>
    public short Status { get; init; }

    /// <summary>The optimistic concurrency token.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public long Version
    {
        get => _version;
        init => _version = ValidateVersion(value);
    }

    /// <summary>When the account was created.</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>When the account was last changed.</summary>
    public DateTimeOffset UpdatedAt { get; init; }

    /// <summary>The hash of the one-time recovery code, or <see langword="null"/> when none is stored.</summary>
    /// <exception cref="ArgumentException">The value is blank, too long, or the scheme is missing.</exception>
    public string? RecoveryCodeHash
    {
        get => _recoveryCodeHash;
        init
        {
            var validated = ModelValidation.OptionalText(
                value,
                nameof(RecoveryCodeHash),
                MaxRecoveryCodeHashLength);
            ValidateRecoveryPair(validated, _recoveryCodeScheme);
            _recoveryCodeHash = validated;
        }
    }

    /// <summary>The stable name of the hashing scheme for <see cref="RecoveryCodeHash"/>, or <see langword="null"/>.</summary>
    /// <exception cref="ArgumentException">The value is blank, too long, or the hash is missing.</exception>
    public string? RecoveryCodeScheme
    {
        get => _recoveryCodeScheme;
        init
        {
            var validated = ModelValidation.OptionalText(
                value,
                nameof(RecoveryCodeScheme),
                MaxRecoveryCodeSchemeLength);
            ValidateRecoveryPair(_recoveryCodeHash, validated);
            _recoveryCodeScheme = validated;
        }
    }

    /// <summary>The optional email address used for password recovery.</summary>
    /// <exception cref="ArgumentException">The value is blank or over the column length.</exception>
    public string? Email
    {
        get => _email;
        init => _email = ModelValidation.OptionalText(value, nameof(Email), MaxEmailLength);
    }

    /// <summary>The hash of the single-use password reset token, or <see langword="null"/>.</summary>
    /// <exception cref="ArgumentException">The value is blank, too long, or the token pair is incomplete.</exception>
    public string? PasswordResetTokenHash
    {
        get => _passwordResetTokenHash;
        init
        {
            var validated = ModelValidation.OptionalText(
                value,
                nameof(PasswordResetTokenHash),
                MaxPasswordResetTokenHashLength);
            ValidatePasswordResetToken(validated, _passwordResetTokenScheme, _passwordResetTokenExpiresAt);
            _passwordResetTokenHash = validated;
        }
    }

    /// <summary>The stable name of the hashing scheme for <see cref="PasswordResetTokenHash"/>, or <see langword="null"/>.</summary>
    /// <exception cref="ArgumentException">The value is blank, too long, or the token pair is incomplete.</exception>
    public string? PasswordResetTokenScheme
    {
        get => _passwordResetTokenScheme;
        init
        {
            var validated = ModelValidation.OptionalText(
                value,
                nameof(PasswordResetTokenScheme),
                MaxPasswordResetTokenSchemeLength);
            ValidatePasswordResetToken(_passwordResetTokenHash, validated, _passwordResetTokenExpiresAt);
            _passwordResetTokenScheme = validated;
        }
    }

    /// <summary>When the password reset token expires, or <see langword="null"/> when none is stored.</summary>
    /// <exception cref="ArgumentException">The expiry is missing while a token is stored, or set while none is stored.</exception>
    public DateTimeOffset? PasswordResetTokenExpiresAt
    {
        get => _passwordResetTokenExpiresAt;
        init
        {
            ValidatePasswordResetToken(_passwordResetTokenHash, _passwordResetTokenScheme, value);
            _passwordResetTokenExpiresAt = value;
        }
    }

    /// <summary>
    /// Returns a copy with a new recovery-code hash/scheme pair, or with the pair cleared.
    /// </summary>
    /// <param name="recoveryCodeHash">The new hash, or <see langword="null"/> to clear the code.</param>
    /// <param name="recoveryCodeScheme">The new scheme, or <see langword="null"/> to clear the code.</param>
    /// <returns>A new account record with the pair applied together.</returns>
    /// <remarks>
    /// A <c>with</c> expression assigns the hash and scheme one at a time, so each initializer sees the
    /// other half of the old pair and rejects the transient mismatch. This operation validates and applies
    /// both halves in one step so a caller can rotate or clear a recovery code safely.
    /// </remarks>
    /// <exception cref="ArgumentException">The pair is incomplete, blank or over the column length.</exception>
    public AccountRecord WithRecoveryCode(string? recoveryCodeHash, string? recoveryCodeScheme) =>
        new(
            Id,
            UsernameNormalized,
            UsernameDisplay,
            PasswordHash,
            PasswordScheme,
            Access,
            Status,
            Version,
            CreatedAt,
            UpdatedAt,
            recoveryCodeHash,
            recoveryCodeScheme,
            _email,
            _passwordResetTokenHash,
            _passwordResetTokenScheme,
            _passwordResetTokenExpiresAt);

    /// <summary>Returns a copy with the recovery code cleared.</summary>
    /// <returns>A new account record without recovery-code material.</returns>
    public AccountRecord WithoutRecoveryCode() => WithRecoveryCode(null, null);

    /// <summary>Returns a copy with a new password hash and scheme.</summary>
    /// <param name="passwordHash">The new password hash.</param>
    /// <param name="passwordScheme">The new password scheme.</param>
    /// <param name="updatedAt">When the change happened.</param>
    /// <returns>A new account record with the new password material.</returns>
    /// <exception cref="ArgumentException">The hash or scheme is blank.</exception>
    public AccountRecord WithPassword(string passwordHash, string passwordScheme, DateTimeOffset updatedAt) =>
        new(
            Id,
            UsernameNormalized,
            UsernameDisplay,
            passwordHash,
            passwordScheme,
            Access,
            Status,
            Version,
            CreatedAt,
            updatedAt,
            _recoveryCodeHash,
            _recoveryCodeScheme,
            _email,
            _passwordResetTokenHash,
            _passwordResetTokenScheme,
            _passwordResetTokenExpiresAt);

    /// <summary>Returns a copy with a new single-use password reset token, or with the token cleared.</summary>
    /// <param name="tokenHash">The new token hash, or <see langword="null"/> to clear the token.</param>
    /// <param name="tokenScheme">The new token scheme, or <see langword="null"/> to clear the token.</param>
    /// <param name="expiresAt">When the token expires, or <see langword="null"/> to clear the token.</param>
    /// <returns>A new account record with the token fields applied together.</returns>
    /// <exception cref="ArgumentException">The token fields are inconsistent, blank or over the column length.</exception>
    public AccountRecord WithPasswordResetToken(
        string? tokenHash,
        string? tokenScheme,
        DateTimeOffset? expiresAt) =>
        new(
            Id,
            UsernameNormalized,
            UsernameDisplay,
            PasswordHash,
            PasswordScheme,
            Access,
            Status,
            Version,
            CreatedAt,
            UpdatedAt,
            _recoveryCodeHash,
            _recoveryCodeScheme,
            _email,
            tokenHash,
            tokenScheme,
            expiresAt);

    /// <summary>Returns a copy with the password reset token cleared.</summary>
    /// <returns>A new account record without reset-token material.</returns>
    public AccountRecord WithoutPasswordResetToken() => WithPasswordResetToken(null, null, null);

    /// <summary>Returns a copy with a new optional email address.</summary>
    /// <param name="email">The email address, or <see langword="null"/> to clear it.</param>
    /// <returns>A new account record with the email applied.</returns>
    /// <exception cref="ArgumentException">The email is blank or over the column length.</exception>
    public AccountRecord WithEmail(string? email) =>
        new(
            Id,
            UsernameNormalized,
            UsernameDisplay,
            PasswordHash,
            PasswordScheme,
            Access,
            Status,
            Version,
            CreatedAt,
            UpdatedAt,
            _recoveryCodeHash,
            _recoveryCodeScheme,
            email,
            _passwordResetTokenHash,
            _passwordResetTokenScheme,
            _passwordResetTokenExpiresAt);

    /// <summary>Writes the non-sensitive account shape, redacting credential material.</summary>
    /// <param name="builder">The record text builder.</param>
    /// <returns>Always <see langword="true"/> so the base record prints its suffix.</returns>
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("Id = ");
        builder.Append(Id);
        builder.Append(", UsernameNormalized = ");
        builder.Append(UsernameNormalized);
        builder.Append(", UsernameDisplay = ");
        builder.Append(UsernameDisplay);
        builder.Append(", Access = ");
        builder.Append(Access);
        builder.Append(", Status = ");
        builder.Append(Status);
        builder.Append(", Version = ");
        builder.Append(Version);
        builder.Append(", CreatedAt = ");
        builder.Append(CreatedAt);
        builder.Append(", UpdatedAt = ");
        builder.Append(UpdatedAt);
        builder.Append(", Email = ***, PasswordHash = ***, PasswordScheme = ***, RecoveryCodeHash = ***, RecoveryCodeScheme = ***, PasswordResetTokenHash = ***, PasswordResetTokenScheme = ***, PasswordResetTokenExpiresAt = ***");
        return true;
    }

    private static void ValidateRecoveryPair(string? hash, string? scheme)
    {
        if ((hash is null) != (scheme is null))
        {
            throw new ArgumentException(
                "RecoveryCodeHash and RecoveryCodeScheme must both be set or both be absent.");
        }
    }

    private static void ValidatePasswordResetToken(string? hash, string? scheme, DateTimeOffset? expiresAt)
    {
        if ((hash is null) != (scheme is null))
        {
            throw new ArgumentException(
                "PasswordResetTokenHash and PasswordResetTokenScheme must both be set or both be absent.");
        }

        if ((hash is null) != (expiresAt is null))
        {
            throw new ArgumentException(
                "PasswordResetTokenExpiresAt must be set when and only when a password reset token is stored.");
        }
    }

    private static long ValidateVersion(long value) =>
        value < 0
            ? throw new ArgumentOutOfRangeException(nameof(Version), value, "The version must not be negative.")
            : value;
}
