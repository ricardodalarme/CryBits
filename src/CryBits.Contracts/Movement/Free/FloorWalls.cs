using CryBits.Content.Maps.Tiles;
using CryBits.Core.Math;

namespace CryBits.Contracts.Movement.Free;

/// <summary>The walls a walker sees from the floor it stands on.</summary>
/// <remarks>
/// On a bridge only bridge tiles and stairs are open. From stairs the bridge is open too, even over a wall
/// of the ground. Under a bridge the stairs are the back of a ramp, so they are closed.
/// </remarks>
/// <typeparam name="TGround">The walls of the ground.</typeparam>
/// <param name="ground">The walls of the ground.</param>
/// <param name="floor">The floor the walker is on.</param>
/// <param name="standing">What the tile under its centre carries.</param>
public readonly struct FloorWalls<TGround>(TGround ground, int floor, FloorTiles standing) : IWallGrid
    where TGround : IWallGrid
{
    /// <inheritdoc />
    public bool IsSolid(TilePosition tile)
    {
        var there = ground.FloorsAt(tile);
        if (floor != Floors.Ground)
        {
            return there == FloorTiles.None;
        }

        if ((standing & FloorTiles.Stairs) != 0)
        {
            return ground.IsSolid(tile) && there != FloorTiles.Bridge;
        }

        return ground.IsSolid(tile) || (standing == FloorTiles.Bridge && (there & FloorTiles.Stairs) != 0);
    }

    /// <inheritdoc />
    public FloorTiles FloorsAt(TilePosition tile) => ground.FloorsAt(tile);
}

/// <summary>Walls for those who never leave the ground: stairs are closed to them.</summary>
/// <typeparam name="TGround">The walls of the ground.</typeparam>
/// <param name="ground">The walls of the ground.</param>
public readonly struct GroundOnlyWalls<TGround>(TGround ground) : IWallGrid
    where TGround : IWallGrid
{
    /// <inheritdoc />
    public bool IsSolid(TilePosition tile) => ground.IsSolid(tile) || (ground.FloorsAt(tile) & FloorTiles.Stairs) != 0;
}
