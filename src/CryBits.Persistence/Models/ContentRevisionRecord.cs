using CryBits.Core.Hashing;

namespace CryBits.Persistence.Models;

/// <summary>
/// The durable metadata of one staged or published content revision.
/// </summary>
/// <remarks>
/// <para>
/// A revision is a first-class durable record: it records the content hashes a client must match, the
/// immutable bundle that carries the content, who created it, and when it was promoted. The running
/// server ticks against exactly one <see cref="ContentRevisionStatus.Live"/> revision.
/// </para>
/// <para>
/// <see cref="Status"/> is the stable text vocabulary of <see cref="ContentRevisionStatus"/>; an
/// unknown status is rejected so a typo can never become durable state. A <c>Draft</c> has no
/// <see cref="PromotedAt"/> and a <c>Live</c> revision always has one, so promotion history is never
/// ambiguous. A revision cannot be its own parent.
/// </para>
/// </remarks>
/// <param name="Id">The revision identity.</param>
/// <param name="ParentId">The revision this one was staged from, or <see langword="null"/> for the root.</param>
/// <param name="Status">One of the <see cref="ContentRevisionStatus"/> names.</param>
/// <param name="SchemaHash">The hash of the content schema.</param>
/// <param name="ManifestHash">The hash of the content manifest.</param>
/// <param name="BundleUri">The immutable location of the compiled content bundle.</param>
/// <param name="CreatedBy">The operator or service that created the revision.</param>
/// <param name="CreatedAt">When the revision was created.</param>
/// <param name="PromotedAt">When the revision was promoted to its current status, or <see langword="null"/>.</param>
public sealed record ContentRevisionRecord(
    Guid Id,
    Guid? ParentId,
    string Status,
    ContentHash SchemaHash,
    ContentHash ManifestHash,
    string BundleUri,
    Guid CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PromotedAt)
{
    private readonly Guid _id = ModelValidation.RequireId(Id, nameof(Id));
    private readonly Guid? _parentId = ValidateParent(ParentId, Id);
    private readonly string _status = ValidateStatus(Status, PromotedAt);
    private readonly ContentHash _schemaHash = RequireHash(SchemaHash, nameof(SchemaHash));
    private readonly ContentHash _manifestHash = RequireHash(ManifestHash, nameof(ManifestHash));
    private readonly string _bundleUri = ModelValidation.RequireText(BundleUri, nameof(BundleUri));
    private readonly Guid _createdBy = ModelValidation.RequireId(CreatedBy, nameof(CreatedBy));
    private readonly DateTimeOffset? _promotedAt = PromotedAt;

    /// <summary>The revision identity.</summary>
    /// <exception cref="ArgumentException">The identity is empty or equals <see cref="ParentId"/>.</exception>
    public Guid Id
    {
        get => _id;
        init
        {
            var id = ModelValidation.RequireId(value, nameof(Id));
            if (_parentId == id)
            {
                throw new ArgumentException("A content revision cannot be its own parent.", nameof(Id));
            }

            _id = id;
        }
    }

    /// <summary>The revision this one was staged from, or <see langword="null"/> for the root.</summary>
    /// <exception cref="ArgumentException">The value is <see cref="Guid.Empty"/> or equals <see cref="Id"/>.</exception>
    public Guid? ParentId
    {
        get => _parentId;
        init => _parentId = ValidateParent(value, Id);
    }

    /// <summary>One of the <see cref="ContentRevisionStatus"/> names.</summary>
    /// <exception cref="ArgumentException">
    /// The status is not a defined name, a draft carries <see cref="PromotedAt"/>, or a live revision
    /// has no <see cref="PromotedAt"/>.
    /// </exception>
    public string Status
    {
        get => _status;
        init
        {
            var status = ValidateStatus(value, _promotedAt);
            _status = status;
        }
    }

    /// <summary>When the revision was promoted to its current status, or <see langword="null"/>.</summary>
    /// <exception cref="ArgumentException">
    /// A live revision has no timestamp or a draft carries one.
    /// </exception>
    public DateTimeOffset? PromotedAt
    {
        get => _promotedAt;
        init => _promotedAt = ValidatePromotedAt(value, _status);
    }

    /// <summary>The hash of the content schema.</summary>
    /// <exception cref="ArgumentException">The hash is <see cref="ContentHash.Empty"/>.</exception>
    public ContentHash SchemaHash
    {
        get => _schemaHash;
        init => _schemaHash = RequireHash(value, nameof(SchemaHash));
    }

    /// <summary>The hash of the content manifest.</summary>
    /// <exception cref="ArgumentException">The hash is <see cref="ContentHash.Empty"/>.</exception>
    public ContentHash ManifestHash
    {
        get => _manifestHash;
        init => _manifestHash = RequireHash(value, nameof(ManifestHash));
    }

    /// <summary>The immutable location of the compiled content bundle.</summary>
    /// <exception cref="ArgumentException">The value is blank.</exception>
    public string BundleUri
    {
        get => _bundleUri;
        init => _bundleUri = ModelValidation.RequireText(value, nameof(BundleUri));
    }

    /// <summary>The operator or service that created the revision.</summary>
    /// <exception cref="ArgumentException">The identity is empty.</exception>
    public Guid CreatedBy
    {
        get => _createdBy;
        init => _createdBy = ModelValidation.RequireId(value, nameof(CreatedBy));
    }

    /// <summary>Returns <see langword="true"/> when the revision is the live one.</summary>
    public bool IsLive => string.Equals(Status, ContentRevisionStatus.Live, StringComparison.Ordinal);

    /// <summary>Returns a revision at a new lifecycle status with its promotion timestamp.</summary>
    /// <param name="status">The target <see cref="ContentRevisionStatus"/> name.</param>
    /// <param name="promotedAt">When the new status took effect, or <see langword="null"/> for a draft.</param>
    /// <returns>A new revision with the same content metadata and a validated status.</returns>
    /// <remarks>
    /// Use this method instead of a single <c>with</c> expression when both the status and the
    /// promotion timestamp change: the setters validate each half against the previous value, while
    /// this method validates the final pair.
    /// </remarks>
    /// <exception cref="ArgumentException">The status or lifecycle pair is invalid.</exception>
    public ContentRevisionRecord WithPromotion(string status, DateTimeOffset? promotedAt) =>
        new(
            Id,
            ParentId,
            status,
            SchemaHash,
            ManifestHash,
            BundleUri,
            CreatedBy,
            CreatedAt,
            promotedAt);

    private static string ValidateStatus(string value, DateTimeOffset? promotedAt)
    {
        if (!ContentRevisionStatus.IsKnown(value))
        {
            throw new ArgumentException(
                $"'{value}' is not a defined content revision status.",
                nameof(Status));
        }

        if (string.Equals(value, ContentRevisionStatus.Draft, StringComparison.Ordinal) && promotedAt is not null)
        {
            throw new ArgumentException(
                "A draft content revision cannot carry a promotion timestamp.",
                nameof(Status));
        }

        if (string.Equals(value, ContentRevisionStatus.Live, StringComparison.Ordinal) && promotedAt is null)
        {
            throw new ArgumentException(
                "A live content revision must carry a promotion timestamp.",
                nameof(Status));
        }

        return value;
    }

    private static DateTimeOffset? ValidatePromotedAt(DateTimeOffset? value, string status) =>
        status switch
        {
            ContentRevisionStatus.Draft when value is not null =>
                throw new ArgumentException(
                    "A draft content revision cannot carry a promotion timestamp.",
                    nameof(PromotedAt)),
            ContentRevisionStatus.Live when value is null =>
                throw new ArgumentException(
                    "A live content revision must carry a promotion timestamp.",
                    nameof(PromotedAt)),
            _ => value,
        };

    private static Guid? ValidateParent(Guid? value, Guid id)
    {
        var parent = ModelValidation.OptionalId(value, nameof(ParentId));
        return parent == id
            ? throw new ArgumentException("A content revision cannot be its own parent.", nameof(ParentId))
            : parent;
    }

    private static ContentHash RequireHash(ContentHash value, string parameterName) =>
        value == ContentHash.Empty
            ? throw new ArgumentException("A content revision must carry a real content hash.", parameterName)
            : value;
}
