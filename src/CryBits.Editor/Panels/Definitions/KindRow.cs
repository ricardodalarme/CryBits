using CryBits.Content.Catalogs;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>One kind of the tree.</summary>
public sealed record KindRow(ContentType Kind)
{
    /// <summary>What the row says.</summary>
    public string Title => Kind.Title;

    /// <inheritdoc />
    public override string ToString() => Title;
}
