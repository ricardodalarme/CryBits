using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Map;

namespace CryBits.Editor.Panels.Maps;

/// <summary>
/// Editor-only map checks that complement the draft validation pass.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Content.Validation.ContentValidator"/> owns the content contract: reference
/// integrity, palette index range, chunk manifests, spatial placement, and attribute mirrors. The
/// editor does not repeat those rules. It adds the checks a live editing surface can answer but the
/// validator cannot: duplicate palette entries, tiles that address an intentionally empty palette
/// slot, and tile source rectangles that fall outside the referenced asset.
/// </para>
/// <para>
/// Every diagnostic names the same <c>map/{id}</c> or <c>map/{id}/chunk/x,y</c> source the validator
/// uses, so the existing diagnostics panel can navigate to the document with its normal resolver.
/// </para>
/// </remarks>
public static class MapValidationScanner
{
    /// <summary>Two palette entries reference the same asset.</summary>
    public const string DuplicatePaletteAsset = "map.editor.duplicate-palette-asset";

    /// <summary>A tile addresses a palette slot that carries no asset.</summary>
    public const string EmptyPaletteTile = "map.editor.empty-palette-tile";

    /// <summary>A tile source rectangle falls outside the referenced asset.</summary>
    public const string TileSourceOutOfBounds = "map.editor.tile-source-out-of-bounds";

    /// <summary>Scans a draft map and its asset catalog.</summary>
    /// <param name="map">The draft map to scan.</param>
    /// <param name="assets">The asset catalog of the same revision.</param>
    /// <param name="tileSize">The tile size of the game.</param>
    /// <returns>The editor diagnostics in stable map, chunk, layer, and tile order.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static ImmutableArray<Diagnostic> Scan(
        MapContent map,
        AssetCatalog assets,
        int tileSize = MapSceneBuilder.TilePixels
    )
    {
        ArgumentNullException.ThrowIfNull(map);

        return Scan([map], assets, tileSize);
    }

    /// <summary>Scans every draft map against one asset catalog.</summary>
    /// <param name="maps">The draft maps, in catalog order.</param>
    /// <param name="assets">The asset catalog of the same revision.</param>
    /// <param name="tileSize">The tile size of the game.</param>
    /// <returns>The editor diagnostics for every map in stable map, chunk, layer, and tile order.</returns>
    /// <remarks>
    /// The editor scans the whole draft, not only the selected map, so the diagnostics panel counts
    /// describe the whole draft the author is about to publish.
    /// </remarks>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static ImmutableArray<Diagnostic> Scan(
        IEnumerable<MapContent> maps,
        AssetCatalog assets,
        int tileSize = MapSceneBuilder.TilePixels
    )
    {
        ArgumentNullException.ThrowIfNull(maps);
        ArgumentNullException.ThrowIfNull(assets);

        var diagnostics = ImmutableArray.CreateBuilder<Diagnostic>();
        foreach (var map in maps)
        {
            ArgumentNullException.ThrowIfNull(map);

            ScanPalette(map.Definition, diagnostics);
            ScanChunks(map, assets, tileSize, diagnostics);
        }

        return diagnostics.ToImmutable();
    }

    /// <summary>Reports duplicate non-empty palette entries.</summary>
    /// <param name="definition">The map to scan.</param>
    /// <param name="diagnostics">The destination list.</param>
    private static void ScanPalette(MapDefinition definition, ImmutableArray<Diagnostic>.Builder diagnostics)
    {
        var seen = new HashSet<AssetId>();
        var palette = definition.AssetPalette;
        for (var index = 0; index < palette.Length; index++)
        {
            var asset = palette[index];
            if (asset.IsEmpty || seen.Add(asset))
            {
                continue;
            }

            diagnostics.Add(
                new Diagnostic(
                    DuplicatePaletteAsset,
                    DiagnosticSeverity.Warning,
                    FormattableString.Invariant(
                        $"Palette slot {index} repeats asset '{asset.Value:D}'; both slots draw the same asset."
                    ),
                    FormattableString.Invariant($"map/{definition.Id.Value:D}")
                )
            );
        }
    }

    /// <summary>Reports empty palette references and out-of-bounds tile sources.</summary>
    /// <param name="map">The map to scan.</param>
    /// <param name="assets">The asset catalog of the same revision.</param>
    /// <param name="diagnostics">The destination list.</param>
    /// <param name="tileSize">The tile size of the game.</param>
    private static void ScanChunks(
        MapContent map,
        AssetCatalog assets,
        int tileSize,
        ImmutableArray<Diagnostic>.Builder diagnostics
    )
    {
        var definition = map.Definition;
        var palette = definition.AssetPalette;

        foreach (var entry in definition.Chunks.All)
        {
            if (!map.TryGetChunk(entry.Coord, out var chunk))
            {
                continue;
            }

            ScanLayer(definition, palette, assets, entry.Coord, chunk.Ground, "ground", tileSize, diagnostics);
            ScanLayer(definition, palette, assets, entry.Coord, chunk.Fringe, "fringe", tileSize, diagnostics);
        }
    }

    /// <summary>Scans one authored tile layer of a chunk.</summary>
    /// <param name="definition">The owning map.</param>
    /// <param name="palette">The map palette.</param>
    /// <param name="assets">The asset catalog of the same revision.</param>
    /// <param name="coord">The chunk coordinate.</param>
    /// <param name="layer">The authored layer.</param>
    /// <param name="layerName">The layer name used in messages.</param>
    /// <param name="diagnostics">The destination list.</param>
    /// <param name="tileSize">The tile size of the game.</param>
    private static void ScanLayer(
        MapDefinition definition,
        ImmutableArray<AssetId> palette,
        AssetCatalog assets,
        ChunkCoord coord,
        TileLayer layer,
        string layerName,
        int tileSize,
        ImmutableArray<Diagnostic>.Builder diagnostics
    )
    {
        if (layer.IsEmpty)
        {
            return;
        }

        var source = FormattableString.Invariant($"map/{definition.Id.Value:D}/chunk/{coord.X},{coord.Y}");

        for (var index = 0; index < TileLayer.Length; index++)
        {
            var assetIndex = layer.AssetIndex[index];
            if (assetIndex >= palette.Length)
            {
                // Out-of-range indices are the validator's content.reference.invalid-palette-index.
                continue;
            }

            var asset = palette[assetIndex];
            if (asset.IsEmpty)
            {
                var intentionalEmpty =
                    layer.SourceX[index] == 0 && layer.SourceY[index] == 0 && layer.Flags[index] == TileFlags.None;
                if (intentionalEmpty)
                {
                    // A default cell at an empty slot is how an unauthored cell is represented at any
                    // palette index; the slot itself carries no asset, so nothing is drawn.
                    continue;
                }

                diagnostics.Add(
                    new Diagnostic(
                        EmptyPaletteTile,
                        DiagnosticSeverity.Warning,
                        FormattableString.Invariant(
                            $"The {layerName} tile at local index {index} addresses empty palette slot {assetIndex} and draws nothing."
                        ),
                        source
                    )
                );
                continue;
            }

            if (!assets.TryGet(asset, out var descriptor) || descriptor.Width <= 0 || descriptor.Height <= 0)
            {
                // A missing palette asset is the validator's content.reference.missing-asset.
                continue;
            }

            int sourceX = layer.SourceX[index];
            int sourceY = layer.SourceY[index];
            if ((long)sourceX + tileSize > descriptor.Width || (long)sourceY + tileSize > descriptor.Height)
            {
                diagnostics.Add(
                    new Diagnostic(
                        TileSourceOutOfBounds,
                        DiagnosticSeverity.Error,
                        FormattableString.Invariant(
                            $"The {layerName} tile at local index {index} uses source {sourceX},{sourceY}, which does not fit inside the {descriptor.Width}x{descriptor.Height} asset."
                        ),
                        source
                    )
                );
            }
        }
    }
}
