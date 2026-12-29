using CryBits.Core.Hashing;

namespace CryBits.Persistence.Records;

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
    DateTimeOffset? PromotedAt
)
{
    /// <summary>The revision identity.</summary>
    /// <exception cref="ArgumentException">The identity is empty or equals <see cref="ParentId"/>.</exception>
    public Guid Id
    {
        get;
        init
        {
            var id = ModelValidation.RequireId(value, nameof(Id));
            if (ParentId == id)
            {
                throw new ArgumentException("A content revision cannot be its own parent.", nameof(Id));
            }

            field = id;
        }
    } = ModelValidation.RequireId(Id, nameof(Id));

    /// <summary>The revision this one was staged from, or <see langword="null"/> for the root.</summary>
    /// <exception cref="ArgumentException">The value is <see cref="Guid.Empty"/> or equals <see cref="Id"/>.</exception>
    public Guid? ParentId
    {
        get;
        init => field = ValidateParent(value, Id);
    } = ValidateParent(ParentId, Id);

    /// <summary>One of the <see cref="ContentRevisionStatus"/> names.</summary>
    /// <exception cref="ArgumentException">
    /// The status is not a defined name, a draft carries <see cref="PromotedAt"/>, or a live revision
    /// has no <see cref="PromotedAt"/>.
    /// </exception>
    public string Status
    {
        get;
        init
        {
            var status = ValidateStatus(value, PromotedAt);
            field = status;
        }
    } = ValidateStatus(Status, PromotedAt);

    /// <summary>When the revision was promoted to its current status, or <see langword="null"/>.</summary>
    /// <exception cref="ArgumentException">
    /// A live revision has no timestamp or a draft carries one.
    /// </exception>
    public DateTimeOffset? PromotedAt
    {
        get;
        init => field = ValidatePromotedAt(value, Status);
    } = PromotedAt;

    /// <summary>The hash of the content schema.</summary>
    /// <exception cref="ArgumentException">The hash is <see cref="ContentHash.Empty"/>.</exception>
    public ContentHash SchemaHash
    {
        get;
        init => field = RequireHash(value, nameof(SchemaHash));
    } = RequireHash(SchemaHash, nameof(SchemaHash));

    /// <summary>The hash of the content manifest.</summary>
    /// <exception cref="ArgumentException">The hash is <see cref="ContentHash.Empty"/>.</exception>
    public ContentHash ManifestHash
    {
        get;
        init => field = RequireHash(value, nameof(ManifestHash));
    } = RequireHash(ManifestHash, nameof(ManifestHash));

    /// <summary>The immutable location of the compiled content bundle.</summary>
    /// <exception cref="ArgumentException">The value is blank.</exception>
    public string BundleUri
    {
        get;
        init => field = ModelValidation.RequireText(value, nameof(BundleUri));
    } = ModelValidation.RequireText(BundleUri, nameof(BundleUri));

    /// <summary>The operator or service that created the revision.</summary>
    /// <exception cref="ArgumentException">The identity is empty.</exception>
    public Guid CreatedBy
    {
        get;
        init => field = ModelValidation.RequireId(value, nameof(CreatedBy));
    } = ModelValidation.RequireId(CreatedBy, nameof(CreatedBy));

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
        new(Id, ParentId, status, SchemaHash, ManifestHash, BundleUri, CreatedBy, CreatedAt, promotedAt);

    private static string ValidateStatus(string value, DateTimeOffset? promotedAt)
    {
        if (!ContentRevisionStatus.IsKnown(value))
        {
            throw new ArgumentException($"'{value}' is not a defined content revision status.", nameof(Status));
        }

        if (string.Equals(value, ContentRevisionStatus.Draft, StringComparison.Ordinal) && promotedAt is not null)
        {
            throw new ArgumentException("A draft content revision cannot carry a promotion timestamp.", nameof(Status));
        }

        if (string.Equals(value, ContentRevisionStatus.Live, StringComparison.Ordinal) && promotedAt is null)
        {
            throw new ArgumentException("A live content revision must carry a promotion timestamp.", nameof(Status));
        }

        return value;
    }

    private static DateTimeOffset? ValidatePromotedAt(DateTimeOffset? value, string status) =>
        status switch
        {
            ContentRevisionStatus.Draft when value is not null => throw new ArgumentException(
                "A draft content revision cannot carry a promotion timestamp.",
                nameof(PromotedAt)
            ),
            ContentRevisionStatus.Live when value is null => throw new ArgumentException(
                "A live content revision must carry a promotion timestamp.",
                nameof(PromotedAt)
            ),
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
