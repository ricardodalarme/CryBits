using Avalonia.Media;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Tilesets;

/// <summary>One entry in the tileset list.</summary>
/// <param name="Id">The tileset identity.</param>
/// <param name="Label">The display label.</param>
/// <param name="Caption">The image size and tile count.</param>
/// <param name="Thumbnail">The image, or <see langword="null"/> when the image is not held locally.</param>
public sealed record TilesetListEntry(Guid Id, string Label, string Caption, IImage? Thumbnail)
{
    /// <inheritdoc />
    public override string ToString() => Label;
}

/// <summary>One tile of the atlas.</summary>
/// <param name="Index">The tile index.</param>
/// <param name="X">The source X coordinate.</param>
/// <param name="Y">The source Y coordinate.</param>
/// <param name="Width">The source width.</param>
/// <param name="Height">The source height.</param>
/// <param name="Blocked">Whether the tile is marked as blocked.</param>
/// <param name="Flags">How the tile is drawn.</param>
public sealed record AtlasTileRow(int Index, int X, int Y, int Width, int Height, bool Blocked, string Flags);

/// <summary>One autotile rule of the tileset.</summary>
/// <param name="Name">The rule name.</param>
/// <param name="Caption">The layout and tile count.</param>
public sealed record AutotileRow(string Name, string Caption)
{
    /// <inheritdoc />
    public override string ToString() => Name;
}

/// <summary>One document that uses an asset.</summary>
/// <param name="Name">The name the author knows it by.</param>
/// <param name="Kind">What it is, such as a map.</param>
public sealed record UsageRow(string Name, string Kind);

/// <summary>One asset offered by the usage view.</summary>
/// <param name="Id">The asset identity.</param>
/// <param name="Hash">The asset content hash.</param>
/// <param name="Size">The asset page size, or <see cref="ImageSize.Empty"/> for a non-visual asset.</param>
/// <param name="Label">The display label.</param>
public sealed record AssetChoice(AssetId Id, ContentHash Hash, ImageSize Size, string Label)
{
    /// <inheritdoc />
    public override string ToString() => Label;
}
