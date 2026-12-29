namespace CryBits.Persistence.EntityFrameworkCore.Entities;

/// <summary>The stored shape of a <see cref="Records.BanRecord"/>.</summary>
public sealed class BanEntity
{
    /// <summary>The ban identity.</summary>
    public Guid Id { get; set; }

    /// <summary>The kind of subject the ban applies to.</summary>
    public int Kind { get; set; }

    /// <summary>The normalized subject key.</summary>
    public string Target { get; set; } = string.Empty;

    /// <summary>The optional human-readable reason.</summary>
    public string? Reason { get; set; }

    /// <summary>Who issued the ban.</summary>
    public string BannedBy { get; set; } = string.Empty;

    /// <summary>When the ban was created.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When the ban ends, or <see langword="null"/> for a permanent ban.</summary>
    public DateTimeOffset? ExpiresAt { get; set; }
}
