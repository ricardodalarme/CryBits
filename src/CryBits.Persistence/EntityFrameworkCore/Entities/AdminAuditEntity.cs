namespace CryBits.Persistence.EntityFrameworkCore.Entities;

/// <summary>The stored shape of an <see cref="Records.AdminAuditRecord"/>.</summary>
public sealed class AdminAuditEntity
{
    /// <summary>The audit record identity.</summary>
    public Guid Id { get; set; }

    /// <summary>When the attempt happened.</summary>
    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>Who requested the command.</summary>
    public string Requester { get; set; } = string.Empty;

    /// <summary>The authenticated account, or an empty identity for a host console command.</summary>
    public Guid RequesterAccountId { get; set; }

    /// <summary>The administrative role held by the requester when it is a built-in level.</summary>
    public byte Role { get; set; }

    /// <summary>The content identity of the assigned staff role, or empty for a built-in level.</summary>
    public Guid RoleId { get; set; }

    /// <summary>The content staff role's name key or localized name, or empty for a built-in level.</summary>
    public string RoleName { get; set; } = string.Empty;

    /// <summary>The command name.</summary>
    public string Command { get; set; } = string.Empty;

    /// <summary>The command's primary target, or an empty string.</summary>
    public string Target { get; set; } = string.Empty;

    /// <summary>The stable outcome label.</summary>
    public string Outcome { get; set; } = string.Empty;

    /// <summary>The stable failure code, or an empty string on success.</summary>
    public string ErrorCode { get; set; } = string.Empty;
}
