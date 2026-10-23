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
/// unknown status is rejected so a typo can never become durable state.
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
    private readonly Guid? _parentId = ModelValidation.OptionalId(ParentId, nameof(ParentId));
    private readonly string _status = ValidateStatus(Status);
    private readonly ContentHash _schemaHash = RequireHash(SchemaHash, nameof(SchemaHash));
    private readonly ContentHash _manifestHash = RequireHash(ManifestHash, nameof(ManifestHash));
    private readonly string _bundleUri = ModelValidation.RequireText(BundleUri, nameof(BundleUri));
    private readonly Guid _createdBy = ModelValidation.RequireId(CreatedBy, nameof(CreatedBy));

    /// <summary>The revision identity.</summary>
    /// <exception cref="ArgumentException">The identity is empty.</exception>
    public Guid Id
    {
        get => _id;
        init => _id = ModelValidation.RequireId(value, nameof(Id));
    }

    /// <summary>The revision this one was staged from, or <see langword="null"/> for the root.</summary>
    /// <exception cref="ArgumentException">The value is <see cref="Guid.Empty"/>.</exception>
    public Guid? ParentId
    {
        get => _parentId;
        init => _parentId = ModelValidation.OptionalId(value, nameof(ParentId));
    }

    /// <summary>One of the <see cref="ContentRevisionStatus"/> names.</summary>
    /// <exception cref="ArgumentException">The status is not a defined name.</exception>
    public string Status
    {
        get => _status;
        init => _status = ValidateStatus(value);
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

    private static string ValidateStatus(string value) =>
        ContentRevisionStatus.IsKnown(value)
            ? value
            : throw new ArgumentException(
                $"'{value}' is not a defined content revision status.",
                nameof(Status));

    private static ContentHash RequireHash(ContentHash value, string parameterName) =>
        value == ContentHash.Empty
            ? throw new ArgumentException("A content revision must carry a real content hash.", parameterName)
            : value;
}
