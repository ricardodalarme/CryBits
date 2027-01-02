using System.Collections.Immutable;
using CryBits.Content.Maps;
using CryBits.Rendering.DrawLists;

namespace CryBits.Rendering.Map;

/// <summary>The cached commands of one map layer inside one chunk.</summary>
/// <param name="Id">The layer.</param>
/// <param name="Kind">Whether it is drawn below or above characters.</param>
/// <param name="RenderLayer">The render layer of its commands, its own so no other map layer sorts between them.</param>
/// <param name="Tiles">The tile commands, including the base frame of animated tiles.</param>
public sealed record MapLayerDrawList(MapLayerId Id, MapLayerKind Kind, int RenderLayer, DrawList Tiles)
{
    /// <summary>The commands without animated tiles, for a frame that redraws those from the shared clock.</summary>
    public DrawList StaticTiles { get; init; } = DrawList.Empty;

    /// <summary>The animated tile templates of the layer in canonical tile order.</summary>
    public ImmutableArray<AnimatedTileTemplate> AnimatedTiles { get; init; } = [];
}

/// <summary>
/// The cached draw lists of one map chunk, one per map layer.
/// </summary>
/// <remarks>
/// <para>
/// Ground layers draw below every entity and fringe layers draw above every character, so the layers cannot be
/// merged into one list without interleaving characters between them.
/// </para>
/// <para>
/// <see cref="Layers"/> holds every layer of the map in draw order, painted here or not, so the same index names
/// the same layer in every chunk of the map. The lists are immutable and are reused every frame.
/// </para>
/// </remarks>
/// <param name="Key">The cache identity of the chunk.</param>
/// <param name="Layers">The layers from the bottom one up.</param>
public sealed record MapChunkDrawList(MapChunkKey Key, ImmutableArray<MapLayerDrawList> Layers)
{
    /// <summary>The total number of tile commands in all layers.</summary>
    public int CommandCount => Layers.Sum(static layer => layer.Tiles.Count);
}
