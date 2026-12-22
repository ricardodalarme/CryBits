using CryBits.Rendering.DrawLists;
using System.Collections.Immutable;

namespace CryBits.Rendering.Map;

/// <summary>
/// The cached draw lists of one map chunk, split by map layer.
/// </summary>
/// <remarks>
/// <para>
/// The ground layer draws below every entity and the fringe layer draws above every character, so the
/// two cannot be merged into one list without interleaving characters between them. Keeping them apart
/// lets the scene builder splice the per-frame entity list between two static lists.
/// </para>
/// <para>
/// Both lists are immutable and are reused every frame until the cache is invalidated.
/// </para>
/// </remarks>
/// <param name="Key">The cache identity of the chunk.</param>
/// <param name="Ground">The ground layer commands, including the base frame of animated tiles.</param>
/// <param name="Fringe">The fringe layer commands, including the base frame of animated tiles.</param>
public sealed record MapChunkDrawList(MapChunkKey Key, DrawList Ground, DrawList Fringe)
{
    /// <summary>
    /// The ground commands without animated tiles, for a frame that redraws them from the shared
    /// clock. Defaults to <see cref="DrawList.Empty"/> when a chunk has no animated tiles.
    /// </summary>
    public DrawList GroundWithoutAnimated { get; init; } = DrawList.Empty;

    /// <summary>
    /// The fringe commands without animated tiles, for a frame that redraws them from the shared
    /// clock. Defaults to <see cref="DrawList.Empty"/> when a chunk has no animated tiles.
    /// </summary>
    public DrawList FringeWithoutAnimated { get; init; } = DrawList.Empty;

    /// <summary>The animated tile templates of the chunk in canonical tile order.</summary>
    public ImmutableArray<AnimatedTileTemplate> AnimatedTiles { get; init; } = [];

    /// <summary>The total number of commands in both layers.</summary>
    public int CommandCount => Ground.Count + Fringe.Count;
}
