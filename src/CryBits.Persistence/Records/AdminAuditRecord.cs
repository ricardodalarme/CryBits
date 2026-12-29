namespace CryBits.Persistence.Records;

/// <summary>The durable record of one administrative command attempt.</summary>
#pragma warning disable IDE1006 // Constructor parameter names are the persisted JSON and EF field names.
public sealed record AdminAuditRecord
{
    /// <summary>The largest accepted text field length.</summary>
    public const int MaxTextLength = 256;

    private readonly Guid _id;
    private readonly string _requester;
    private readonly string _command;
    private readonly string _target;
    private readonly string _outcome;
    private readonly string _errorCode;
    private readonly string _roleName;

    /// <summary>Creates an audit record.</summary>
    /// <param name="Id">The audit record identity.</param>
    /// <param name="OccurredAt">When the attempt happened.</param>
    /// <param name="Requester">Who requested it.</param>
    /// <param name="RequesterAccountId">The authenticated account, or <see cref="Guid.Empty"/> for a host console command.</param>
    /// <param name="Role">The role the requester held at the time.</param>
    /// <param name="Command">The command name.</param>
    /// <param name="Target">The command's primary target, or an empty string when it names none.</param>
    /// <param name="Outcome">The stable outcome label (<c>succeeded</c>, <c>failed</c> or <c>denied</c>).</param>
    /// <param name="ErrorCode">The stable failure code, or an empty string on success.</param>
    /// <param name="RoleId">The content identity of the assigned staff role, or empty for a built-in level.</param>
    /// <param name="RoleName">The content role's name key or localized name, or empty for a built-in level.</param>
    /// <exception cref="ArgumentException">A text field is blank where required or too long.</exception>
    public AdminAuditRecord(
        Guid Id,
        DateTimeOffset OccurredAt,
        string Requester,
        Guid RequesterAccountId,
        byte Role,
        string Command,
        string Target,
        string Outcome,
        string ErrorCode,
        Guid RoleId = default,
        string RoleName = ""
    )
    {
        _id = Id == Guid.Empty ? throw new ArgumentException("An audit identity must not be empty.", nameof(Id)) : Id;
        this.OccurredAt = OccurredAt;
        _requester = ValidateRequired(Requester, nameof(Requester));
        this.RequesterAccountId = RequesterAccountId;
        this.Role = Role;
        _command = ValidateRequired(Command, nameof(Command));
        _target = ValidateOptional(Target, nameof(Target));
        _outcome = ValidateRequired(Outcome, nameof(Outcome));
        _errorCode = ValidateOptional(ErrorCode, nameof(ErrorCode));
        this.RoleId = RoleId;
        _roleName = ValidateOptional(RoleName, nameof(RoleName));
    }

    /// <summary>The audit record identity.</summary>
    public Guid Id
    {
        get => _id;
        init =>
            _id =
                value == Guid.Empty
                    ? throw new ArgumentException("An audit identity must not be empty.", nameof(Id))
                    : value;
    }

    /// <summary>When the attempt happened.</summary>
    public DateTimeOffset OccurredAt { get; init; }

    /// <summary>Who requested the command.</summary>
    public string Requester
    {
        get => _requester;
        init => _requester = ValidateRequired(value, nameof(Requester));
    }

    /// <summary>The authenticated account, or <see cref="Guid.Empty"/> for a host console command.</summary>
    public Guid RequesterAccountId { get; init; }

    /// <summary>The administrative role held by the requester when it is a built-in level.</summary>
    public byte Role { get; init; }

    /// <summary>The content identity of the assigned staff role, or empty for a built-in level.</summary>
    public Guid RoleId { get; init; }

    /// <summary>The content staff role's name key or localized name, or empty for a built-in level.</summary>
    public string RoleName
    {
        get => _roleName;
        init => _roleName = ValidateOptional(value, nameof(RoleName));
    }

    /// <summary>The command name.</summary>
    public string Command
    {
        get => _command;
        init => _command = ValidateRequired(value, nameof(Command));
    }

    /// <summary>The command's primary target, or an empty string when it names none.</summary>
    public string Target
    {
        get => _target;
        init => _target = ValidateOptional(value, nameof(Target));
    }

    /// <summary>The stable outcome label.</summary>
    public string Outcome
    {
        get => _outcome;
        init => _outcome = ValidateRequired(value, nameof(Outcome));
    }

    /// <summary>The stable failure code, or an empty string on success.</summary>
    public string ErrorCode
    {
        get => _errorCode;
        init => _errorCode = ValidateOptional(value, nameof(ErrorCode));
    }

    private static string ValidateRequired(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("The value must not be blank.", name);
        }

        if (value.Length > MaxTextLength)
        {
            throw new ArgumentException($"The value must not exceed {MaxTextLength} characters.", name);
        }

        return value;
    }

    private static string ValidateOptional(string? value, string name)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (value.Length > MaxTextLength)
        {
            throw new ArgumentException($"The value must not exceed {MaxTextLength} characters.", name);
        }

        return value;
    }
}
#pragma warning restore IDE1006
