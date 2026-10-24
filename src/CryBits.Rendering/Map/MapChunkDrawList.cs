using CryBits.Rendering.DrawLists;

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
/// <param name="Ground">The ground layer commands.</param>
/// <param name="Fringe">The fringe layer commands.</param>
public sealed record MapChunkDrawList(MapChunkKey Key, DrawList Ground, DrawList Fringe)
{
    /// <summary>The total number of commands in both layers.</summary>
    public int CommandCount => Ground.Count + Fringe.Count;
}
