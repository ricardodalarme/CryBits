using System.Collections.Immutable;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Hashing;

namespace CryBits.Content.Pipeline.Workspace.Diffs;

/// <summary>
/// One changed document in a <see cref="WorkspaceDiff"/>.
/// </summary>
/// <remarks>
/// The change carries only document hashes, never document bytes. A repeated diff of the same draft
/// therefore produces the same values and cannot leak large payloads into logs or transport.
/// </remarks>
/// <param name="Path">The changed document.</param>
/// <param name="Kind">The kind of change.</param>
/// <param name="Before">The base document hash, or <see langword="null"/> when the document was absent.</param>
/// <param name="After">The draft document hash, or <see langword="null"/> when the document was removed.</param>
public readonly record struct DocumentChange(
    DocumentPath Path,
    ChangeKind Kind,
    ContentHash? Before,
    ContentHash? After
);

/// <summary>
/// The document-level difference between a workspace base snapshot and its draft.
/// </summary>
/// <remarks>
/// <para>
/// Changes are ordered by <see cref="DocumentPath"/>: document kind, definition kind, identity, chunk
/// coordinate, locale, then localization key. Map chunk changes are reported per chunk; a map metadata
/// document is reported only when its own metadata changed, because the chunk manifest is derived.
/// </para>
/// <para>
/// A diff only compares a draft against its own base, so it never reports a conflict.
/// <see cref="HasConflicts"/> is reserved for callers that combine a diff with a three-way merge
/// report.
/// </para>
/// </remarks>
/// <param name="Changes">The changed documents in stable order.</param>
/// <param name="HasConflicts">Whether the caller knows the change set conflicts with another lane.</param>
public sealed record WorkspaceDiff(ImmutableArray<DocumentChange> Changes, bool HasConflicts)
{
    /// <summary>A diff with no changes and no conflicts.</summary>
    public static WorkspaceDiff Empty { get; } = new([], false);

    /// <summary>Returns <see langword="true"/> when at least one document changed.</summary>
    public bool HasChanges => !Changes.IsDefaultOrEmpty;
}
