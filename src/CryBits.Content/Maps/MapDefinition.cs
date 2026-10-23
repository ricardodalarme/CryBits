using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using System.Collections.Immutable;

namespace CryBits.Content.Maps;

/// <summary>
/// The immutable metadata document of one map.
/// </summary>
/// <remarks>
/// <para>
/// A definition carries everything that is shared by the map's chunks: its identity, bounds,
/// environment, map-scoped asset palette, chunk manifest, spawns, NPC placements, warp edges, and
/// revision. Chunk payloads live in <see cref="MapContent"/>.
/// </para>
/// <para>
/// <see cref="AssetPalette"/> is map-scoped and shared by every chunk and both tile layers; every
/// <see cref="TileLayer.AssetIndex"/> is an index into it. The palette is limited to
/// <see cref="MaxAssetPaletteLength"/> entries because indices are <see cref="ushort"/> values.
/// </para>
/// <para>
/// The definition holds no mutable state and performs no I/O. Reference integrity, bounds coverage,
/// and palette index validation are content-validation concerns, not construction guards.
/// </para>
/// </remarks>
public sealed record MapDefinition
{
    private readonly ImmutableArray<AssetId> _assetPalette = [];
    private readonly ChunkIndex _chunks = ChunkIndex.Empty;
    private readonly ImmutableArray<SpawnPoint> _spawns = [];
    private readonly ImmutableArray<NpcPlacement> _npcs = [];
    private readonly ImmutableArray<WarpEdge> _warps = [];

    /// <summary>The maximum number of entries in <see cref="AssetPalette"/>.</summary>
    public const int MaxAssetPaletteLength = ushort.MaxValue;

    /// <summary>The stable identity of the map.</summary>
    public required MapId Id { get; init; }

    /// <summary>The zone that simulates the map.</summary>
    public required ZoneId Zone { get; init; }

    /// <summary>The localization key of the display name.</summary>
    public required LocalizationKey Name { get; init; }

    /// <summary>The tile bounds of the map, in tiles.</summary>
    public required TileRect Bounds { get; init; }

    /// <summary>The ambient presentation settings of the map.</summary>
    public required MapEnvironment Environment { get; init; }

    /// <summary>
    /// The map-scoped asset palette. Every tile asset index in every chunk and layer indexes this
    /// array.
    /// </summary>
    public ImmutableArray<AssetId> AssetPalette
    {
        get => _assetPalette;
        init => _assetPalette = ContentArrays.Normalize(value);
    }

    /// <summary>The manifest of the chunks that belong to the map.</summary>
    public ChunkIndex Chunks
    {
        get => _chunks;
        init => _chunks = value ?? ChunkIndex.Empty;
    }

    /// <summary>The named spawn points of the map.</summary>
    public ImmutableArray<SpawnPoint> Spawns
    {
        get => _spawns;
        init => _spawns = ContentArrays.Normalize(value);
    }

    /// <summary>The NPC placements of the map.</summary>
    public ImmutableArray<NpcPlacement> Npcs
    {
        get => _npcs;
        init => _npcs = ContentArrays.Normalize(value);
    }

    /// <summary>The directed warp edges of the map.</summary>
    public ImmutableArray<WarpEdge> Warps
    {
        get => _warps;
        init => _warps = ContentArrays.Normalize(value);
    }

    /// <summary>The content revision of the map.</summary>
    public int Revision { get; init; }

    /// <summary>The number of assets in <see cref="AssetPalette"/>.</summary>
    public int AssetPaletteLength => _assetPalette.Length;

    /// <summary>Determines whether a tile lies inside <see cref="Bounds"/>.</summary>
    /// <param name="position">The global tile position to test.</param>
    /// <returns><see langword="true"/> when the tile is inside the half-open bounds.</returns>
    public bool Contains(TilePosition position) => Bounds.Contains(position);

    /// <summary>Determines whether an asset index addresses an entry in <see cref="AssetPalette"/>.</summary>
    /// <param name="assetIndex">The palette index to test.</param>
    /// <returns><see langword="true"/> when the index is inside the palette.</returns>
    public bool IsValidAssetIndex(int assetIndex) => (uint)assetIndex < (uint)_assetPalette.Length;
}
