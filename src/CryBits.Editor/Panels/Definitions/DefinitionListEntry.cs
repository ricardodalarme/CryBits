using CryBits.Content.Catalogs;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>One entry in the definition list.</summary>
/// <param name="Kind">The definition kind.</param>
/// <param name="Id">The definition identity.</param>
/// <param name="Label">The display label.</param>
public sealed record DefinitionListEntry(ContentType Kind, Guid Id, string Label)
{
    /// <summary>What kind of one it is, such as an item's category.</summary>
    public string Subtitle { get; init; } = string.Empty;

    /// <inheritdoc />
    public override string ToString() => Label;
}
