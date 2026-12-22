using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline.Workspace.Documents;
using System.Collections.Immutable;

namespace CryBits.Content.Pipeline.Workspace.Publishing;

/// <summary>
/// The complete, validated draft handed to a candidate compiler.
/// </summary>
/// <remarks>
/// The snapshot carries definitions, maps, assets, rules, and localization. UI documents live outside
/// <see cref="ContentSnapshot"/> because W2-C has no UI catalog, so they travel beside it. A compiler
/// host must stage both halves; a UI-only draft is therefore visible to the port instead of compiling
/// as an empty success.
/// </remarks>
/// <param name="Snapshot">The materialized content snapshot.</param>
/// <param name="UiDocuments">The draft UI documents in identity order.</param>
public sealed record CandidateDraft(
    ContentSnapshot Snapshot,
    ImmutableArray<UiDocument> UiDocuments)
{
    /// <summary>Creates a draft that only carries snapshot content.</summary>
    /// <param name="snapshot">The materialized content snapshot.</param>
    /// <returns>A draft with no UI documents.</returns>
    public static CandidateDraft FromSnapshot(ContentSnapshot snapshot) =>
        new(snapshot, []);
}
