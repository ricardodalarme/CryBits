using CryBits.Content.Assets;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Pipeline.Maps;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Editor.Panels.Maps;

/// <summary>
/// One entry of a map's asset palette as the editor palette picker shows it.
/// </summary>
/// <param name="Index">The palette index a tile stores.</param>
/// <param name="Asset">The asset the slot references.</param>
/// <param name="Descriptor">The asset metadata, or <see langword="null"/> when the catalog lacks it.</param>
public sealed record MapPaletteEntry(int Index, AssetId Asset, AssetDescriptor? Descriptor)
{
    /// <summary>The source X cell the paint tool writes inside the asset.</summary>
    /// <summary>The name of the tileset that uses this image, when there is one.</summary>
    public string? Name { get; init; }

    public int SourceX { get; init; }

    /// <summary>The source Y cell the paint tool writes inside the asset.</summary>
    public int SourceY { get; init; }

    /// <summary>The tile flags the paint tool writes.</summary>
    public TileFlags Flags { get; init; }

    /// <summary>The tileset that owns the autotile rule, or <see langword="null"/> for a plain asset entry.</summary>
    public TilesetDefinition? Tileset { get; init; }

    /// <summary>The autotile rule this palette entry paints, or <see langword="null"/> for a plain tile.</summary>
    public AutotileDefinition? Autotile { get; init; }

    /// <summary>Whether the slot is an intentional empty tile.</summary>
    public bool IsEmpty => Asset.IsEmpty;

    /// <summary>The label shown by the palette picker.</summary>
    public string DisplayText =>
        Autotile is { } autotile
            ? FormattableString.Invariant($"{Name ?? "autotile"} · {autotile.Name} ({autotile.Layout})")
        : Name is { } name ? name
        : IsEmpty ? FormattableString.Invariant($"{Index}: empty")
        : Descriptor is { } descriptor
            ? FormattableString.Invariant(
                $"{Index}: {descriptor.Width}x{descriptor.Height} {Short(Asset)} · @{SourceX},{SourceY} {Flags}"
            )
        : FormattableString.Invariant($"{Index}: {Short(Asset)} (missing)");

    /// <summary>Returns the entry with a different source cell and flags.</summary>
    /// <param name="sourceX">The source X cell.</param>
    /// <param name="sourceY">The source Y cell.</param>
    /// <param name="flags">The tile flags.</param>
    /// <returns>The palette selection with the requested cell.</returns>
    public MapPaletteEntry WithCell(int sourceX, int sourceY, TileFlags flags) =>
        this with
        {
            SourceX = sourceX,
            SourceY = sourceY,
            Flags = flags,
        };

    private static string Short(AssetId asset) => asset.Value.ToString("D")[..8];
}

/// <summary>
/// The authored state of one selected tile, read from the draft.
/// </summary>
/// <remarks>
/// The snapshot is read-only: it never mutates the draft and never stages an edit. The inspector and
/// the tests share it, so what the author sees is exactly what the document holds.
/// </remarks>
/// <param name="Position">The selected global tile.</param>
/// <param name="Layer">The layer the selection is inspected on.</param>
/// <param name="Ground">The ground tile, or <see langword="null"/> when the layer has no authored cell.</param>
/// <param name="Fringe">The fringe tile, or <see langword="null"/> when the layer has no authored cell.</param>
/// <param name="Blocked">Whether the collision mask blocks the tile.</param>
/// <param name="Attribute">The authored sparse attribute, or <see langword="null"/> when none.</param>
/// <param name="Spawn">The authored spawn on the tile, or <see langword="null"/> when none.</param>
/// <param name="Npc">The NPC placement on the tile, or <see langword="null"/> when none.</param>
/// <param name="Warp">The warp that starts on the tile, or <see langword="null"/> when none.</param>
public sealed record MapSelection(
    TilePosition Position,
    MapTileLayer Layer,
    MapTile? Ground,
    MapTile? Fringe,
    bool Blocked,
    TileAttribute? Attribute,
    SpawnPoint? Spawn,
    NpcPlacement? Npc,
    WarpEdge? Warp
)
{
    /// <summary>Reads the authored state of a tile.</summary>
    /// <param name="map">The draft map.</param>
    /// <param name="position">The global tile position.</param>
    /// <param name="layer">The layer the selection is inspected on.</param>
    /// <returns>The immutable selection snapshot.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="map"/> is <see langword="null"/>.</exception>
    public static MapSelection Read(MapContent map, TilePosition position, MapTileLayer layer)
    {
        ArgumentNullException.ThrowIfNull(map);

        var definition = map.Definition;
        var coord = TileGeometry.ChunkOf(position);
        var localIndex = TileGeometry.LocalIndex(position);

        MapTile? ground = null;
        MapTile? fringe = null;
        var blocked = false;
        TileAttribute? attribute = null;

        if (map.TryGetChunk(coord, out var chunk))
        {
            if (!chunk.Ground.IsEmpty)
            {
                ground = chunk.Ground[localIndex];
            }

            if (!chunk.Fringe.IsEmpty)
            {
                fringe = chunk.Fringe[localIndex];
            }

            blocked = chunk.Collision.IsBlocked(TileGeometry.LocalX(localIndex), TileGeometry.LocalY(localIndex));
            chunk.TryGetAttribute(localIndex, out attribute);
        }

        return new MapSelection(
            position,
            layer,
            ground,
            fringe,
            blocked,
            attribute,
            MapEditing.FindSpawn(definition, position),
            MapEditing.FindNpc(definition, position),
            MapEditing.FindWarp(definition, position)
        );
    }

    /// <summary>The tile value addressed by the active layer.</summary>
    public MapTile? ActiveTile => Layer == MapTileLayer.Ground ? Ground : Fringe;

    /// <summary>The palette index addressed by the active layer, or <see langword="null"/> when no cell is authored.</summary>
    public int? ActivePaletteIndex => ActiveTile?.AssetIndex;
}
