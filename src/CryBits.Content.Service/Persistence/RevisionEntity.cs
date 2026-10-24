namespace CryBits.Content.Service.Persistence;

/// <summary>The lifecycle state of a content revision.</summary>
/// <remarks>
/// The numeric values are persisted and must never be renumbered. <see cref="Live"/> appears at most
/// once, enforced by a filtered unique index and by the promotion transaction.
/// </remarks>
public enum RevisionStatus
{
    /// <summary>The revision was validated and its bundle is stored.</summary>
    Validated = 1,

    /// <summary>The revision is the current live catalog source.</summary>
    Live = 2,

    /// <summary>The revision was live and was superseded or rolled back.</summary>
    Archived = 3,

    /// <summary>Validation failed; no bundle was stored for this attempt.</summary>
    Failed = 4,
}

/// <summary>
/// One published or attempted content revision.
/// </summary>
/// <remarks>
/// Revision rows carry the bundle identity, the schema identity, the validation report hash, and the
/// audit actor. The row is metadata only: bundle bytes live in the content-addressed store.
/// </remarks>
public sealed class RevisionEntity
{
    /// <summary>The revision identity, also the bundle store key.</summary>
    public Guid Revision { get; set; }

    /// <summary>The revision this one was compiled from, when known.</summary>
    public Guid? ParentRevision { get; set; }

    /// <summary>The lifecycle status.</summary>
    public RevisionStatus Status { get; set; }

    /// <summary>The SHA-256 hash of the stored bundle.</summary>
    public string BundleHash { get; set; } = string.Empty;

    /// <summary>The content schema identity the bundle was compiled against.</summary>
    public string SchemaHash { get; set; } = string.Empty;

    /// <summary>The SHA-256 hash of the serialized validation report.</summary>
    public string ValidationReportHash { get; set; } = string.Empty;

    /// <summary>
    /// The serialized validation report as canonical JSON text.
    /// </summary>
    /// <remarks>
    /// The column is <c>text</c>, not <c>jsonb</c>: its exact bytes are hashed, and PostgreSQL's
    /// <c>jsonb</c> normalizes whitespace and key order, which would break the report hash.
    /// </remarks>
    public string ReportJson { get; set; } = "{}";

    /// <summary>When the revision row was created.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// The creation instant as Unix milliseconds.
    /// </summary>
    /// <remarks>
    /// Listing orders on this integer so the query is portable across providers; SQLite cannot order
    /// by a <see cref="DateTimeOffset"/> expression, while PostgreSQL can.
    /// </remarks>
    public long CreatedAtUnixMilliseconds { get; set; }

    /// <summary>The actor that published the revision.</summary>
    public string CreatedBy { get; set; } = string.Empty;

    /// <summary>When the revision became live, or <see langword="null"/> when it never did.</summary>
    public DateTimeOffset? LiveAt { get; set; }
}
