using CryBits.Content.Maps;
using CryBits.Core.Math;

namespace CryBits.Content.Validation;

/// <summary>
/// Deterministic iteration helpers shared by the map rule groups.
/// </summary>
/// <remarks>
/// A map's payload lookup is an immutable dictionary, whose enumeration order is an implementation
/// detail. Sorting the coordinates keeps every rule group's traversal stable across processes and
/// matches the manifest order of <see cref="MapDefinition.Chunks"/>.
/// </remarks>
internal static class MapIteration
{
    /// <summary>Returns the payload coordinates of a map in deterministic ascending order.</summary>
    /// <param name="map">The map whose payload coordinates to enumerate.</param>
    /// <returns>The chunk coordinates sorted by X and then Y.</returns>
    internal static List<ChunkCoord> SortedChunkCoordinates(MapContent map)
    {
        var coords = new List<ChunkCoord>(map.Chunks.Count);
        foreach (var pair in map.Chunks)
        {
            coords.Add(pair.Key);
        }

        coords.Sort(static (left, right) => left.X != right.X
            ? left.X.CompareTo(right.X)
            : left.Y.CompareTo(right.Y));

        return coords;
    }
}
