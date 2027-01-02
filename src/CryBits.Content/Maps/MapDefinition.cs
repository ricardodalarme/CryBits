using System.Collections.Immutable;
using System.Text.Json.Serialization;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Maps.Tiles;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Maps;

/// <summary>
/// The immutable metadata document of one map.
/// </summary>
/// <remarks>
/// <para>
/// A definition carries everything that is shared by the map's chunks: its identity, bounds,
/// environment, tile layers, map-scoped asset palette, chunk manifest, spawns, NPC placements, warp edges, and
/// revision. Chunk payloads live in <see cref="MapContent"/>.
/// </para>
/// <para>
/// <see cref="AssetPalette"/> is map-scoped and shared by every chunk and every tile layer; every
/// <see cref="TileLayer.AssetIndex"/> is an index into it. The initializer rejects a palette longer
/// than <see cref="MaxAssetPaletteLength"/> entries, because indices are <see cref="ushort"/> values;
/// W2-D validates that every authored index addresses the palette.
/// </para>
/// <para>
/// <see cref="Warps"/> and <see cref="Spawns"/> are the authored source of truth for map traversal and
/// spawn sites. <see cref="TileAttribute.Warp"/> and <see cref="TileAttribute.Spawn"/> are a
/// per-tile mirror that the content compiler materializes from these arrays for runtime
/// <c>IMapCollision</c> and spawn lookup; the mirror is derived data and never the authoritative
/// authored record.
/// </para>
/// <para>
/// The definition is a <see langword="record"/>, so its compiler-generated equality compares the
/// arrays by reference, not by content. Record equality is therefore not content equality: compare
/// <see cref="MapChunk.Hash"/> or the bundle's content hash when deciding whether two snapshots are
/// the same content.
/// </para>
/// <para>
/// The definition holds no mutable state and performs no I/O. Reference integrity and bounds coverage
/// are content-validation concerns, not construction guards.
/// </para>
/// </remarks>
[FormType(
    TextKey = "map",
    NameHelp = "The name players read when they enter the map.",
    Groups = ["General", "Environment", "Sky", "Sound", "Minimap"]
)]
public sealed record MapDefinition
{
    /// <summary>The maximum number of entries in <see cref="AssetPalette"/>.</summary>
    public const int MaxAssetPaletteLength = ushort.MaxValue;

    /// <summary>The stable identity of the map.</summary>
    [Form(Hidden = true)]
    public required MapId Id { get; init; }

    /// <summary>The zone that simulates the map.</summary>
    [Form(Hidden = true)]
    public required ZoneId Zone { get; init; }

    /// <summary>The localization key of the display name.</summary>
    public required LocalizationKey Name { get; init; }

    /// <summary>The tile bounds of the map, in tiles.</summary>
    [Form(Group = "General")]
    public required TileRect Bounds { get; init; }

    /// <summary>Whether players can hurt each other on this map.</summary>
    [Form(Hidden = true)]
    public MapFightRule FightRule { get; init; }

    /// <summary>Whether each party or player gets their own copy of this map.</summary>
    [Form(Hidden = true)]
    public MapCopyRule Copy { get; init; }

    /// <summary>What this map changes about dying on it.</summary>
    [Form(Hidden = true)]
    public MapDeathRule Death { get; init; }

    /// <summary>How this map is shown on the player's minimap.</summary>
    [Form(Group = "Minimap")]
    public MapMinimap Minimap { get; init; }

    /// <summary>The ambient presentation settings of the map.</summary>
    [Form(Group = "Environment")]
    public required MapEnvironment Environment { get; init; }

    /// <summary>
    /// The tile layers. List order is draw order within a kind; see <see cref="MapLayer.Problem"/> for the
    /// rules a map's layers follow.
    /// </summary>
    [Form(Hidden = true)]
    public required ImmutableArray<MapLayer> Layers
    {
        get;
        init => field = ContentArrays.Normalize(value);
    }

    /// <summary>
    /// The map-scoped asset palette. Every tile asset index in every chunk and layer indexes this
    /// array. Slot 0 is always <see cref="AssetId.Empty"/>, so a cell nobody painted is see-through.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The palette contains more than <see cref="MaxAssetPaletteLength"/> entries.
    /// </exception>
    /// <remarks>
    /// A <c>with { AssetPalette = default }</c> expression is normalized to an empty palette.
    /// </remarks>
    [Form(Hidden = true)]
    public ImmutableArray<AssetId> AssetPalette
    {
        get;
        init
        {
            var palette = ContentArrays.Normalize(value);
            if (palette.Length > MaxAssetPaletteLength)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(AssetPalette),
                    palette.Length,
                    FormattableString.Invariant(
                        $"An asset palette cannot contain more than {MaxAssetPaletteLength} entries, but it contains {palette.Length}."
                    )
                );
            }

            field = palette;
        }
    } = [AssetId.Empty];

    /// <summary>
    /// The manifest of the chunks that belong to the map, in ascending coordinate order.
    /// </summary>
    /// <remarks>
    /// A publishable map pairs every entry with a payload whose hash matches; see
    /// <see cref="MapContent.ValidateManifest"/>. An empty chunk is absent from the manifest.
    /// </remarks>
    // Tiles are binary in a bundle and have a row layout of their own in a map file.
    [JsonIgnore]
    [Form(Hidden = true)]
    public ChunkIndex Chunks
    {
        get;
        init => field = value ?? ChunkIndex.Empty;
    } = ChunkIndex.Empty;

    /// <summary>The named spawn points of the map, the authored source of truth for spawn sites.</summary>
    /// <remarks>
    /// The per-tile <see cref="TileAttribute.Spawn"/> mirror is materialized by the compiler.
    /// </remarks>
    [Form(Hidden = true)]
    public ImmutableArray<SpawnPoint> Spawns
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>The NPC placements of the map, the authored source of truth for NPC spawns.</summary>
    /// <remarks>
    /// The per-tile <see cref="TileAttribute.Spawn"/> mirror is materialized by the compiler.
    /// </remarks>
    [Form(Hidden = true)]
    public ImmutableArray<NpcPlacement> Npcs
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>The directed warp edges of the map, the authored source of truth for warps.</summary>
    /// <remarks>
    /// The per-tile <see cref="TileAttribute.Warp"/> mirror is materialized by the compiler.
    /// </remarks>
    [Form(Hidden = true)]
    public ImmutableArray<WarpEdge> Warps
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>The rectangular warp, event and safe areas of the map, sorted by identifier.</summary>
    [Form(Hidden = true)]
    public ImmutableArray<MapArea> Areas
    {
        get;
        init
        {
            var areas = ContentArrays.Normalize(value);
            if (areas.Length > 1)
            {
                areas = areas.Sort(static (left, right) => left.Id.CompareTo(right.Id));
            }

            field = areas;
        }
    } = [];

    /// <summary>The event copies on this map, ordered by key.</summary>
    [Form(Hidden = true)]
    public ImmutableArray<EventPlacement> Events
    {
        get;
        init
        {
            var events = ContentArrays.Normalize(value);
            field = events.Length > 1 ? events.Sort(static (left, right) => left.Key.CompareTo(right.Key)) : events;
        }
    } = [];

    /// <summary>The content revision of the map.</summary>
    [Form(Hidden = true)]
    public int Revision { get; init; }

    /// <summary>The number of assets in <see cref="AssetPalette"/>.</summary>
    public int AssetPaletteLength => AssetPalette.Length;

    /// <summary>The layers from the bottom one up: ground layers in list order, then fringe layers.</summary>
    public IEnumerable<MapLayer> DrawOrder() =>
        Layers
            .Where(static layer => layer.Kind == MapLayerKind.Ground)
            .Concat(Layers.Where(static layer => layer.Kind == MapLayerKind.Fringe));

    /// <summary>The layer with an id, or <see langword="null"/> when the map has none.</summary>
    /// <param name="id">The layer identity.</param>
    public MapLayer? FindLayer(MapLayerId id) => Layers.FirstOrDefault(layer => layer.Id == id);

    /// <summary>Determines whether a tile lies inside <see cref="Bounds"/>.</summary>
    /// <param name="position">The global tile position to test.</param>
    /// <returns><see langword="true"/> when the tile is inside the half-open bounds.</returns>
    public bool Contains(TilePosition position) => Bounds.Contains(position);

    /// <summary>
    /// Whether walking from this map to another stays in the same simulation: both on one zone and neither
    /// copied per party or player, or both the same map.
    /// </summary>
    /// <param name="other">The destination map.</param>
    public bool SharesZoneWith(MapDefinition other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return other.Id == Id || (other.Zone == Zone && Copy.IsShared && other.Copy.IsShared);
    }

    /// <summary>Determines whether an asset index addresses an entry in <see cref="AssetPalette"/>.</summary>
    /// <param name="assetIndex">The palette index to test.</param>
    /// <returns><see langword="true"/> when the index is inside the palette.</returns>
    public bool IsValidAssetIndex(int assetIndex) => (uint)assetIndex < (uint)AssetPalette.Length;
}
