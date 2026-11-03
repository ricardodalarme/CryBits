using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Editors.Modules.Tilesets;

/// <summary>Builds a tile grid from an image.</summary>
/// <remarks>
/// The grid is a pure row-major projection of the image dimensions, so the preview, the authored tiles,
/// and the tests agree on exactly one indexing scheme.
/// </remarks>
public static class TileGridBuilder
{
    /// <summary>Cuts an image into row-major tiles.</summary>
    /// <param name="size">The image dimensions.</param>
    /// <param name="tileWidth">The tile width in pixels.</param>
    /// <param name="tileHeight">The tile height in pixels.</param>
    /// <returns>The tiles, in index order.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A tile dimension is not positive.</exception>
    public static ImmutableArray<TilesetTile> Build(ImageSize size, int tileWidth, int tileHeight)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tileWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tileHeight);

        if (size.Width <= 0 || size.Height <= 0)
        {
            return [];
        }

        var columns = size.Width / tileWidth;
        var rows = size.Height / tileHeight;
        if (columns == 0 || rows == 0)
        {
            return [];
        }

        var tiles = ImmutableArray.CreateBuilder<TilesetTile>(columns * rows);
        var index = 0;
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                tiles.Add(new TilesetTile(
                    index++,
                    column * tileWidth,
                    row * tileHeight,
                    tileWidth,
                    tileHeight,
                    Blocked: false,
                    TileFlags.None));
            }
        }

        return tiles.ToImmutable();
    }
}

/// <summary>
/// Editor-only tileset and atlas checks.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="CryBits.Content.Validation.ContentValidator"/> owns reference integrity and asset
/// metadata. This validator answers the questions an import surface must answer before it lets the
/// author stage tiles: duplicate tile indices, tiles that fall outside the imported page, frames that
/// overlap, and paint palette indices that do not resolve to the tileset texture.
/// </para>
/// <para>
/// Diagnostics use the <c>tileset/{id}</c> source the workspace resolver understands, so the existing
/// diagnostics panel navigates to the tileset definition.
/// </para>
/// </remarks>
public static class TilesetAtlasValidator
{
    /// <summary>A tile index is declared more than once.</summary>
    public const string DuplicateTileIndex = "tileset.editor.duplicate-tile-index";

    /// <summary>A tile source rectangle falls outside the imported page.</summary>
    public const string TileOutOfBounds = "tileset.editor.tile-out-of-bounds";

    /// <summary>Two tiles occupy overlapping source rectangles.</summary>
    public const string OverlappingTile = "tileset.editor.overlapping-tile";

    /// <summary>A tile has a non-positive size.</summary>
    public const string InvalidTileSize = "tileset.editor.invalid-tile-size";

    /// <summary>The tileset declares tile dimensions that are not positive.</summary>
    public const string InvalidTileDimensions = "tileset.editor.invalid-tile-dimensions";

    /// <summary>A paint palette index does not address the map palette.</summary>
    public const string PaletteIndexOutOfRange = "tileset.editor.palette-index-out-of-range";

    /// <summary>A paint palette index addresses a different asset than the tileset texture.</summary>
    public const string PaletteTextureMismatch = "tileset.editor.palette-texture-mismatch";

    /// <summary>The tileset texture is absent from the map palette.</summary>
    public const string TextureMissingFromPalette = "tileset.editor.texture-missing-from-palette";

    /// <summary>Validates the tile geometry of a tileset against the imported page size.</summary>
    /// <param name="tileset">The tileset to validate.</param>
    /// <param name="imageSize">The imported page size, or <see cref="ImageSize.Empty"/> when unknown.</param>
    /// <returns>The atlas diagnostics in tile index order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="tileset"/> is <see langword="null"/>.</exception>
    public static ImmutableArray<Diagnostic> Validate(TilesetDefinition tileset, ImageSize imageSize)
    {
        ArgumentNullException.ThrowIfNull(tileset);

        var diagnostics = ImmutableArray.CreateBuilder<Diagnostic>();
        var source = Source(tileset.Id);

        if (tileset.TileWidth <= 0 || tileset.TileHeight <= 0)
        {
            diagnostics.Add(new Diagnostic(
                InvalidTileDimensions,
                DiagnosticSeverity.Error,
                FormattableString.Invariant(
                    $"The tile size {tileset.TileWidth}x{tileset.TileHeight} must be positive."),
                source));
            return diagnostics.ToImmutable();
        }

        var tiles = tileset.Tiles;
        var seen = new HashSet<int>(tiles.Length);
        foreach (var tile in tiles)
        {
            if (!seen.Add(tile.Index))
            {
                diagnostics.Add(new Diagnostic(
                    DuplicateTileIndex,
                    DiagnosticSeverity.Error,
                    FormattableString.Invariant($"The tile index {tile.Index} is declared more than once."),
                    source));
            }
        }

        var ordered = tiles.Sort(static (left, right) => left.Index.CompareTo(right.Index));
        foreach (var tile in ordered)
        {
            if (tile.Width <= 0 || tile.Height <= 0)
            {
                diagnostics.Add(new Diagnostic(
                    InvalidTileSize,
                    DiagnosticSeverity.Error,
                    FormattableString.Invariant(
                        $"The tile {tile.Index} has size {tile.Width}x{tile.Height}; both must be positive."),
                    source));
                continue;
            }

            if (imageSize.Width > 0 &&
                imageSize.Height > 0 &&
                ((long)tile.SourceX + tile.Width > imageSize.Width ||
                 (long)tile.SourceY + tile.Height > imageSize.Height))
            {
                diagnostics.Add(new Diagnostic(
                    TileOutOfBounds,
                    DiagnosticSeverity.Error,
                    FormattableString.Invariant(
                        $"The tile {tile.Index} at {tile.SourceX},{tile.SourceY} does not fit inside the {imageSize.Width}x{imageSize.Height} page."),
                    source));
            }
        }

        foreach (var overlap in FindOverlaps(tiles.Sort(static (left, right) =>
                 {
                     var result = left.SourceY.CompareTo(right.SourceY);
                     return result != 0 ? result : left.SourceX.CompareTo(right.SourceX);
                 })))
        {
            diagnostics.Add(new Diagnostic(
                OverlappingTile,
                DiagnosticSeverity.Error,
                FormattableString.Invariant(
                    $"The tiles {overlap.Left} and {overlap.Right} overlap; one page cell cannot carry two tiles."),
                source));
        }

        return diagnostics.ToImmutable();
    }

    /// <summary>Validates the tileset's paint indices against one map palette.</summary>
    /// <param name="map">The map whose palette paints the tileset.</param>
    /// <param name="tileset">The tileset being painted.</param>
    /// <returns>The palette diagnostics for the map.</returns>
    /// <remarks>
    /// A map tile stores an index into the map's asset palette, and the tileset's tile index is the
    /// authoring paint index. A tile can therefore be painted only when its index addresses a palette
    /// slot that resolves to the tileset texture.
    /// </remarks>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static ImmutableArray<Diagnostic> ValidatePalette(MapDefinition map, TilesetDefinition tileset)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(tileset);

        var diagnostics = ImmutableArray.CreateBuilder<Diagnostic>();
        var source = Source(tileset.Id);
        var palette = map.AssetPalette;
        var texturePresent = false;
        for (var index = 0; index < palette.Length; index++)
        {
            if (palette[index] == tileset.Texture)
            {
                texturePresent = true;
                break;
            }
        }

        if (!texturePresent)
        {
            diagnostics.Add(new Diagnostic(
                TextureMissingFromPalette,
                DiagnosticSeverity.Warning,
                FormattableString.Invariant(
                    $"The map palette of {map.Id.Value:D} does not contain the tileset texture {tileset.Texture.Value:D}, so its tiles cannot be painted on this map."),
                source));
        }

        foreach (var tile in tileset.Tiles.Sort(static (left, right) => left.Index.CompareTo(right.Index)))
        {
            if ((uint)tile.Index >= (uint)palette.Length)
            {
                diagnostics.Add(new Diagnostic(
                    PaletteIndexOutOfRange,
                    DiagnosticSeverity.Error,
                    FormattableString.Invariant(
                        $"The tile index {tile.Index} is outside the {palette.Length}-entry palette of {map.Id.Value:D}."),
                    source));
                continue;
            }

            if (palette[tile.Index] != tileset.Texture)
            {
                diagnostics.Add(new Diagnostic(
                    PaletteTextureMismatch,
                    DiagnosticSeverity.Error,
                    FormattableString.Invariant(
                        $"The tile index {tile.Index} addresses palette slot {tile.Index}, which is not the tileset texture {tileset.Texture.Value:D}."),
                    source));
            }
        }

        return diagnostics.ToImmutable();
    }

    /// <summary>Validates the tileset against every map that paints it.</summary>
    /// <param name="maps">The draft maps.</param>
    /// <param name="tileset">The tileset being painted.</param>
    /// <returns>The palette diagnostics for every map, in map identity order.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static ImmutableArray<Diagnostic> ValidatePalette(
        IEnumerable<MapDefinition> maps,
        TilesetDefinition tileset)
    {
        ArgumentNullException.ThrowIfNull(maps);
        ArgumentNullException.ThrowIfNull(tileset);

        var diagnostics = ImmutableArray.CreateBuilder<Diagnostic>();
        foreach (var map in maps.OrderBy(static map => map.Id))
        {
            diagnostics.AddRange(ValidatePalette(map, tileset));
        }

        return diagnostics.ToImmutable();
    }

    private static string Source(ContentId<TilesetDefinition> id) =>
        FormattableString.Invariant($"tileset/{id.Value:D}");

    private static IEnumerable<(int Left, int Right)> FindOverlaps(ImmutableArray<TilesetTile> ordered)
    {
        for (var i = 0; i < ordered.Length; i++)
        {
            var left = ordered[i];
            if (left.Width <= 0 || left.Height <= 0)
            {
                continue;
            }

            for (var j = i + 1; j < ordered.Length; j++)
            {
                var right = ordered[j];
                if (right.SourceY >= left.SourceY + left.Height)
                {
                    break;
                }

                if (right.Width <= 0 || right.Height <= 0)
                {
                    continue;
                }

                if (right.SourceX < left.SourceX + left.Width &&
                    left.SourceX < right.SourceX + right.Width)
                {
                    yield return (left.Index, right.Index);
                }
            }
        }
    }
}
