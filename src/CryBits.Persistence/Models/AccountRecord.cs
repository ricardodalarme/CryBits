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
/// </remarks>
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
public sealed record AccountRecord(
    Guid Id,
    string UsernameNormalized,
    string UsernameDisplay,
    string PasswordHash,
    string PasswordScheme,
    short Access,
    short Status,
    long Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    private readonly Guid _id = ModelValidation.RequireId(Id, nameof(Id));
    private readonly string _usernameNormalized = ModelValidation.RequireText(UsernameNormalized, nameof(UsernameNormalized));
    private readonly string _usernameDisplay = ModelValidation.RequireText(UsernameDisplay, nameof(UsernameDisplay));
    private readonly string _passwordHash = ModelValidation.RequireText(PasswordHash, nameof(PasswordHash));
    private readonly string _passwordScheme = ModelValidation.RequireText(PasswordScheme, nameof(PasswordScheme));
    private readonly long _version = ValidateVersion(Version);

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

    /// <summary>The optimistic concurrency token.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public long Version
    {
        get => _version;
        init => _version = ValidateVersion(value);
    }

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
        builder.Append(", PasswordHash = ***, PasswordScheme = ***");
        return true;
    }

    private static long ValidateVersion(long value) =>
        value < 0
            ? throw new ArgumentOutOfRangeException(nameof(Version), value, "The version must not be negative.")
            : value;
}
