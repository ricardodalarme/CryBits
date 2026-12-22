using CryBits.Core.Math;

namespace CryBits.Simulation.Movement.Free;

/// <summary>
/// The walls a body moves between.
/// </summary>
/// <remarks>
/// Implementations must be deterministic and allocation free, and must report every tile outside the
/// map as solid: that is what keeps bodies on the map.
/// </remarks>
public interface IWallGrid
{
    /// <summary>Determines whether a tile blocks movement.</summary>
    /// <param name="tile">The tile to test.</param>
    /// <returns><see langword="true"/> for walls and for tiles outside the map.</returns>
    bool IsSolid(TilePosition tile);
}
