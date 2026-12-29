namespace CryBits.Persistence.EntityFrameworkCore.Entities;

/// <summary>The stored shape of a <see cref="Records.StaffRoleAssignmentRecord"/>.</summary>
public sealed class StaffRoleAssignmentEntity
{
    /// <summary>The account identity and primary key.</summary>
    public Guid AccountId { get; set; }

    /// <summary>The content identity of the staff role.</summary>
    public Guid RoleId { get; set; }

    /// <summary>Who assigned the role.</summary>
    public string AssignedBy { get; set; } = string.Empty;

    /// <summary>When the role was assigned.</summary>
    public DateTimeOffset AssignedAt { get; set; }
}
