namespace CryBits.Persistence.EntityFrameworkCore.Entities;

/// <summary>
/// The stored shape of an <see cref="Records.AccountRecord"/>.
/// </summary>
/// <remarks>
/// Entity classes are mutable because the provider materializes them. They never leave this assembly:
/// repositories map them to and from the immutable durable records.
/// </remarks>
public sealed class AccountEntity
{
    /// <summary>The account identity.</summary>
    public Guid Id { get; set; }

    /// <summary>The unique normalized username used for lookups.</summary>
    public string UsernameNormalized { get; set; } = string.Empty;

    /// <summary>The username spelling shown to the player.</summary>
    public string UsernameDisplay { get; set; } = string.Empty;

    /// <summary>The password hash in the format named by <see cref="PasswordScheme"/>.</summary>
    public string PasswordHash { get; set; } = string.Empty;

    /// <summary>The stable name of the password hashing scheme.</summary>
    public string PasswordScheme { get; set; } = string.Empty;

    /// <summary>The provider-defined access level flags.</summary>
    public short Access { get; set; }

    /// <summary>The provider-defined account status flags.</summary>
    public short Status { get; set; }

    /// <summary>The optimistic concurrency token.</summary>
    public long Version { get; set; }

    /// <summary>When the account was created.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When the account was last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>The hash of the one-time recovery code, or <see langword="null"/>.</summary>
    public string? RecoveryCodeHash { get; set; }

    /// <summary>The stable name of the recovery-code hashing scheme, or <see langword="null"/>.</summary>
    public string? RecoveryCodeScheme { get; set; }

    /// <summary>The hash of the single-use password reset token, or <see langword="null"/>.</summary>
    public string? PasswordResetTokenHash { get; set; }

    /// <summary>The stable name of the reset-token hashing scheme, or <see langword="null"/>.</summary>
    public string? PasswordResetTokenScheme { get; set; }

    /// <summary>When the password reset token expires, or <see langword="null"/>.</summary>
    public DateTimeOffset? PasswordResetTokenExpiresAt { get; set; }

    /// <summary>When the account's mute ends, or <see langword="null"/> for a permanent or absent mute.</summary>
    public DateTimeOffset? MuteExpiresAt { get; set; }
}
