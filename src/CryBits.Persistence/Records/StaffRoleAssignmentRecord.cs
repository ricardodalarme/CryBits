using System.Text;

namespace CryBits.Persistence.Records;

/// <summary>
/// The durable staff role an account holds, if any.
/// </summary>
/// <remarks>
/// The role identity names a <c>staff_role</c> content definition, not a row in this database. An account
/// without an assignment keeps the engine's built-in level from <see cref="AccountRecord.Access"/>.
/// </remarks>
#pragma warning disable IDE1006 // Constructor parameter names are the persisted JSON and EF field names.
public sealed record StaffRoleAssignmentRecord
{
    /// <summary>The largest accepted name of the member who assigned the role.</summary>
    public const int MaxAssignedByLength = 128;

    private readonly Guid _accountId;
    private readonly Guid _roleId;
    private readonly string _assignedBy;

    /// <summary>Creates an assignment.</summary>
    /// <param name="AccountId">The account identity.</param>
    /// <param name="RoleId">The content identity of the staff role.</param>
    /// <param name="AssignedBy">Who assigned the role, for the record.</param>
    /// <param name="AssignedAt">When the role was assigned.</param>
    /// <exception cref="ArgumentException">An identity is empty, or the assigner is blank or too long.</exception>
    public StaffRoleAssignmentRecord(Guid AccountId, Guid RoleId, string AssignedBy, DateTimeOffset AssignedAt)
    {
        _accountId =
            AccountId == Guid.Empty
                ? throw new ArgumentException("An account identity must not be empty.", nameof(AccountId))
                : AccountId;
        _roleId =
            RoleId == Guid.Empty
                ? throw new ArgumentException("A staff role identity must not be empty.", nameof(RoleId))
                : RoleId;
        _assignedBy = ValidateAssignedBy(AssignedBy);
        this.AssignedAt = AssignedAt;
    }

    /// <summary>The account identity.</summary>
    public Guid AccountId
    {
        get => _accountId;
        init =>
            _accountId =
                value == Guid.Empty
                    ? throw new ArgumentException("An account identity must not be empty.", nameof(AccountId))
                    : value;
    }

    /// <summary>The content identity of the staff role.</summary>
    public Guid RoleId
    {
        get => _roleId;
        init =>
            _roleId =
                value == Guid.Empty
                    ? throw new ArgumentException("A staff role identity must not be empty.", nameof(RoleId))
                    : value;
    }

    /// <summary>Who assigned the role.</summary>
    public string AssignedBy
    {
        get => _assignedBy;
        init => _assignedBy = ValidateAssignedBy(value);
    }

    /// <summary>When the role was assigned.</summary>
    public DateTimeOffset AssignedAt { get; init; }

#pragma warning disable IDE0051 // The compiler calls PrintMembers from ToString.
    /// <summary>Writes the assignment shape.</summary>
    /// <param name="builder">The record text builder.</param>
    /// <returns>Always <see langword="true"/> so the base record prints its suffix.</returns>
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("AccountId = ");
        builder.Append(AccountId);
        builder.Append(", RoleId = ");
        builder.Append(RoleId);
        builder.Append(", AssignedBy = ");
        builder.Append(AssignedBy);
        builder.Append(", AssignedAt = ");
        builder.Append(AssignedAt);
        return true;
    }
#pragma warning restore IDE0051

    private static string ValidateAssignedBy(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("The assigner must not be blank.", nameof(AssignedBy));
        }

        if (value.Length > MaxAssignedByLength)
        {
            throw new ArgumentException(
                $"The assigner must not exceed {MaxAssignedByLength} characters.",
                nameof(AssignedBy)
            );
        }

        return value;
    }
}
#pragma warning restore IDE1006
