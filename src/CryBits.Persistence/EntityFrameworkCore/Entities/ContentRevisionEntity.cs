namespace CryBits.Persistence.EntityFrameworkCore.Entities;

/// <summary>
/// The stored shape of a <see cref="Records.ContentRevisionRecord"/>.
/// </summary>
/// <remarks>
/// Hashes are stored as canonical lowercase SHA-256 hex text. A filtered unique index on
/// <see cref="Status"/> enforces the single-<c>Live</c>-revision rule at the storage level.
/// </remarks>
public sealed class ContentRevisionEntity
{
    /// <summary>The revision identity.</summary>
    public Guid Id { get; set; }

    /// <summary>The revision this one was staged from, or <see langword="null"/>.</summary>
    public Guid? ParentId { get; set; }

    /// <summary>One of the stable revision status names.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>The canonical hex text of the content schema hash.</summary>
    public string SchemaHash { get; set; } = string.Empty;

    /// <summary>The canonical hex text of the content manifest hash.</summary>
    public string ManifestHash { get; set; } = string.Empty;

    /// <summary>The immutable location of the compiled content bundle.</summary>
    public string BundleUri { get; set; } = string.Empty;

    /// <summary>The operator or service that created the revision.</summary>
    public Guid CreatedBy { get; set; }

    /// <summary>When the revision was created.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When the revision was promoted to its current status, or <see langword="null"/>.</summary>
    public DateTimeOffset? PromotedAt { get; set; }

    /// <summary>The parent revision row.</summary>
    public ContentRevisionEntity? Parent { get; set; }
}
