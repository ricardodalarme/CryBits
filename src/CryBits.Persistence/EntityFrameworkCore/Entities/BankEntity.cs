namespace CryBits.Persistence.EntityFrameworkCore.Entities;

/// <summary>The row of one bank of one owner.</summary>
public sealed class BankEntity
{
    /// <summary>Who owns it.</summary>
    public string Owner { get; set; } = string.Empty;

    /// <summary>The bank definition.</summary>
    public Guid BankId { get; set; }

    /// <summary>The contents.</summary>
    public string StateJson { get; set; } = "{}";

    /// <summary>When it last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; }
}
