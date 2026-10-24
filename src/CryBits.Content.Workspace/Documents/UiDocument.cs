using System.Collections.Immutable;

namespace CryBits.Content.Workspace.Documents;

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
/// The content snapshot model of W2-C does not yet carry a UI document catalog, so UI documents live
/// in the workspace draft until the publishing host integrates them. A document is nevertheless a
/// first-class workspace document: it participates in dirty tracking, undo/redo, diffs, and conflict
/// merging.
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
}
