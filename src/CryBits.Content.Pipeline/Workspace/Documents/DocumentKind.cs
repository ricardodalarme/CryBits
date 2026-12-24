namespace CryBits.Content.Pipeline.Workspace.Documents;

/// <summary>
/// The kind of document a <see cref="DocumentPath"/> addresses.
/// </summary>
/// <remarks>
/// The numeric values are part of the workspace ordering contract: diff output and dirty-document
/// reports sort by document kind first, then by the identity inside the kind. They must never be
/// renumbered once published.
/// </remarks>
public enum DocumentKind : byte
{
    /// <summary>No document. The value of <c>default</c> and never a valid path.</summary>
    None = 0,

    /// <summary>One content definition, identified by <see cref="DefinitionKind"/> and identity.</summary>
    Definition = 1,

    /// <summary>The metadata document of one map.</summary>
    Map = 2,

    /// <summary>One chunk payload of a map.</summary>
    MapChunk = 3,

    /// <summary>The game rule tunables.</summary>
    Rules = 4,

    /// <summary>One localization entry, identified by locale and key.</summary>
    Localization = 5,

    /// <summary>One typed UI document.</summary>
    UiDocument = 6,

    /// <summary>The metadata of one asset: how a sheet is cut and animated.</summary>
    Asset = 7,
}
