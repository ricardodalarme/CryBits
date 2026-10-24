using System.ComponentModel.DataAnnotations.Schema;

namespace CryBits.Content.Service.Persistence;

/// <summary>
/// One editable draft stored by the content service.
/// </summary>
/// <remarks>
/// A draft is persisted as its base revision, the serialized edit log, and the content-hash set of the
/// assets the draft references. It never stores a materialized snapshot: reopening replays the edits
/// against the immutable base bundle, which keeps the draft small and makes the base revision the
/// single provenance record.
/// </remarks>
public sealed class WorkspaceEntity
{
    /// <summary>The workspace identity.</summary>
    public Guid Id { get; set; }

    /// <summary>The revision the draft opened against.</summary>
    public Guid BaseRevision { get; set; }

    /// <summary>The revision the draft reports when materialized.</summary>
    public Guid DraftRevision { get; set; }

    /// <summary>The serialized edit log as JSON.</summary>
    public string EditsJson { get; set; } = "[]";

    /// <summary>The referenced asset hashes as a JSON array of lowercase hex strings.</summary>
    public string AssetHashesJson { get; set; } = "[]";

    /// <summary>The optimistic-concurrency version of this row.</summary>
    public int Version { get; set; }

    /// <summary>The actor that opened the workspace.</summary>
    public string CreatedBy { get; set; } = string.Empty;

    /// <summary>When the workspace was opened.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When the draft was last saved.</summary>
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Navigation to the owning base revision.</summary>
    [NotMapped]
    public RevisionEntity? BaseRevisionEntity { get; set; }
}
