using CryBits.Core.Hashing;
using System.Collections.Immutable;

namespace CryBits.Content.Pipeline.Workspace.Documents;

/// <summary>
/// One immutable, workspace-authored UI document.
/// </summary>
/// <remarks>
/// <para>
/// A UI document is a stable identity plus its canonical encoded payload. The workspace treats the
/// payload as opaque bytes and never interprets, reformats, or re-serializes it, so two documents that
/// carry the same encoded text are the same document and a round trip through the workspace cannot
/// change a single byte.
/// </para>
/// <para>
/// The content snapshot model of W2-C does not carry a UI document catalog, so UI documents live in
/// the workspace draft until the publishing host integrates them. A document participates in dirty
/// tracking, undo/redo, diffs, and candidate staging; conflict merging across lanes is W2-H/W9
/// ownership because the merge sees snapshots, which cannot carry UI documents yet. The decision is
/// recorded in the workspace remarks and in the W2-G lane report.
/// </para>
/// <para>
/// Equality is content equality: two documents with the same identity and the same payload bytes are
/// equal even when they are different instances. <c>DocumentFingerprint</c> hashes the payload bytes
/// independently, so an inner payload array is never compared by reference.
/// </para>
/// </remarks>
public sealed record UiDocument
{
    private readonly ImmutableArray<byte> _payload;

    /// <summary>Creates a UI document.</summary>
    /// <param name="id">The document identity. It must not be empty.</param>
    /// <param name="payload">The canonical encoded document payload.</param>
    /// <exception cref="ArgumentException"><paramref name="id"/> is empty.</exception>
    public UiDocument(UiDocumentId id, ImmutableArray<byte> payload)
    {
        if (id.IsEmpty)
        {
            throw new ArgumentException(
                "A UI document requires a non-empty identity.",
                nameof(id));
        }

        Id = id;
        _payload = payload.IsDefault ? [] : payload;
    }

    /// <summary>The document identity.</summary>
    public UiDocumentId Id { get; }

    /// <summary>The canonical encoded document payload.</summary>
    public ImmutableArray<byte> Payload => _payload;

    /// <inheritdoc />
    public bool Equals(UiDocument? other) =>
        other is not null && Id == other.Id && Payload.AsSpan().SequenceEqual(other.Payload.AsSpan());

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Id, ContentHash.From(Payload.AsSpan()));
}
