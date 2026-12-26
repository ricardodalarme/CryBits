using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Maps;

/// <summary>An image or sound a map setting can use, or none.</summary>
/// <param name="Id">The asset, or <see langword="null"/> for none.</param>
/// <param name="Label">The file name.</param>
public sealed record MapAssetChoice(AssetId? Id, string Label)
{
    /// <inheritdoc />
    public override string ToString() => Label;
}
