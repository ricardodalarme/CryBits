namespace CryBits.Persistence.Records;

/// <summary>The kind of subject a ban applies to.</summary>
/// <remarks>
/// The values are storage data and never wire data. An account ban is keyed by the account identity, a
/// character ban by the character identity, and an address ban by the normalized peer address.
/// </remarks>
public enum BanKind
{
    /// <summary>The banned subject is an account identity.</summary>
    Account = 0,

    /// <summary>The banned subject is a character identity.</summary>
    Character = 1,

    /// <summary>The banned subject is a peer address.</summary>
    Address = 2,
}

/// <summary>The durable record of one persistent ban.</summary>
#pragma warning disable IDE1006 // Constructor parameter names are the persisted JSON and EF field names.
public sealed record BanRecord
{
    /// <summary>The largest accepted target or requester length.</summary>
    public const int MaxTargetLength = 128;

    /// <summary>The largest accepted reason length.</summary>
    public const int MaxReasonLength = 256;

    private readonly Guid _id;
    private readonly BanKind _kind;
    private readonly string _target;
    private readonly string? _reason;
    private readonly string _bannedBy;
    private readonly DateTimeOffset? _expiresAt;

    /// <summary>Creates a ban record.</summary>
    /// <param name="Id">The ban identity.</param>
    /// <param name="Kind">The kind of subject the ban applies to.</param>
    /// <param name="Target">The normalized subject key (an account/character identity formatted as a GUID or an address).</param>
    /// <param name="Reason">The optional human-readable reason supplied by the operator.</param>
    /// <param name="BannedBy">Who issued the ban.</param>
    /// <param name="CreatedAt">When the ban was created.</param>
    /// <param name="ExpiresAt">When the ban ends, or <see langword="null"/> for a permanent ban.</param>
    /// <exception cref="ArgumentException">A text field is blank where required or too long.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The ban kind is not recognized, or the expiry is not after creation.</exception>
    public BanRecord(
        Guid Id,
        BanKind Kind,
        string Target,
        string? Reason,
        string BannedBy,
        DateTimeOffset CreatedAt,
        DateTimeOffset? ExpiresAt = null
    )
    {
        _id = Id == Guid.Empty ? throw new ArgumentException("A ban identity must not be empty.", nameof(Id)) : Id;
        _kind = Enum.IsDefined(Kind)
            ? Kind
            : throw new ArgumentOutOfRangeException(nameof(Kind), Kind, "Unknown ban kind.");
        _target = ValidateRequired(Target, nameof(Target));
        _reason = ValidateOptional(Reason, nameof(Reason));
        _bannedBy = ValidateRequired(BannedBy, nameof(BannedBy));
        _expiresAt = ValidateExpiry(ExpiresAt, CreatedAt);
        this.CreatedAt = CreatedAt;
    }

    /// <summary>The ban identity.</summary>
    public Guid Id
    {
        get => _id;
        init =>
            _id =
                value == Guid.Empty
                    ? throw new ArgumentException("A ban identity must not be empty.", nameof(Id))
                    : value;
    }

    /// <summary>The kind of subject the ban applies to.</summary>
    public BanKind Kind
    {
        get => _kind;
        init =>
            _kind = Enum.IsDefined(value)
                ? value
                : throw new ArgumentOutOfRangeException(nameof(Kind), value, "Unknown ban kind.");
    }

    /// <summary>The normalized subject key.</summary>
    public string Target
    {
        get => _target;
        init => _target = ValidateRequired(value, nameof(Target));
    }

    /// <summary>The optional human-readable reason supplied by the operator.</summary>
    public string? Reason
    {
        get => _reason;
        init => _reason = ValidateOptional(value, nameof(Reason));
    }

    /// <summary>Who issued the ban.</summary>
    public string BannedBy
    {
        get => _bannedBy;
        init => _bannedBy = ValidateRequired(value, nameof(BannedBy));
    }

    /// <summary>When the ban was created.</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>When the ban ends, or <see langword="null"/> for a permanent ban.</summary>
    public DateTimeOffset? ExpiresAt
    {
        get => _expiresAt;
        init => _expiresAt = ValidateExpiry(value, CreatedAt);
    }

    private static DateTimeOffset? ValidateExpiry(DateTimeOffset? expiresAt, DateTimeOffset createdAt) =>
        expiresAt is { } expires && expires <= createdAt
            ? throw new ArgumentOutOfRangeException(
                nameof(ExpiresAt),
                expiresAt,
                "A ban expiry must be after its creation."
            )
            : expiresAt;

    private static string ValidateRequired(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("The value must not be blank.", name);
        }

        if (value.Length > MaxTargetLength)
        {
            throw new ArgumentException($"The value must not exceed {MaxTargetLength} characters.", name);
        }

        return value;
    }

    private static string? ValidateOptional(string? value, string name)
    {
        if (value is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("The optional value must be absent or non-blank.", name);
        }

        if (value.Length > MaxReasonLength)
        {
            throw new ArgumentException($"The value must not exceed {MaxReasonLength} characters.", name);
        }

        return value;
    }
}
#pragma warning restore IDE1006
