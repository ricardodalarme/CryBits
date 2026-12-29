using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Contracts.Movement;

/// <summary>
/// The rules of the floors of a map: the ground and, over some tiles, a raised walkway reached by stairs.
/// The server and the player's program use these, so both agree on which floor a character is on.
/// </summary>
/// <remarks>
/// Stairs are part of the ground. A character climbs by stepping from stairs onto a bridge tile, and comes
/// down by stepping from the bridge onto stairs.
/// </remarks>
public static class Floors
{
    /// <summary>The floor everything starts on.</summary>
    public const int Ground = 0;

    /// <summary>The floor of bridges.</summary>
    public const int Raised = 1;

    /// <summary>What a tile of a map carries. Nothing outside the published content.</summary>
    public static FloorTiles At(MapCatalog maps, MapId map, TilePosition tile)
    {
        ArgumentNullException.ThrowIfNull(maps);
        if (
            !maps.TryGet(map, out var content)
            || !content.Definition.Contains(tile)
            || !content.TryGetChunk(ChunkCoord.FromTile(tile), out var chunk)
            || chunk.Attributes.Count == 0
            || !chunk.TryGetAttribute(TileGeometry.LocalIndex(tile), out var attribute)
        )
        {
            return FloorTiles.None;
        }

        return (attribute.Bridge ? FloorTiles.Bridge : FloorTiles.None)
            | (attribute.Stairs ? FloorTiles.Stairs : FloorTiles.None);
    }

    /// <summary>The floor a walker is on after its centre moves from one tile to another.</summary>
    /// <param name="floor">The floor it was on.</param>
    /// <param name="from">What the tile it left carries.</param>
    /// <param name="to">What the tile it entered carries.</param>
    public static int After(int floor, FloorTiles from, FloorTiles to) =>
        to == FloorTiles.Bridge && (floor == Raised || (from & FloorTiles.Stairs) != 0) ? Raised : Ground;

    /// <summary>The floor a shot flies on.</summary>
    /// <remarks>
    /// Stairs lead to both floors, so a shot from them takes the floor of what it is aimed at, or with no aim
    /// the floor of what lies that way.
    /// </remarks>
    /// <param name="maps">The published maps.</param>
    /// <param name="shooter">Where the shot leaves from.</param>
    /// <param name="target">Where the one it is aimed at stands, or none.</param>
    /// <param name="x">The horizontal part of its direction.</param>
    /// <param name="y">The vertical part of its direction.</param>
    public static int OfShot(MapCatalog maps, in Position shooter, Position? target, int x, int y)
    {
        if (shooter.Floor != Ground || (At(maps, shooter.Map, shooter.Tile) & FloorTiles.Stairs) == 0)
        {
            return shooter.Floor;
        }

        if (target is { } aimed)
        {
            return aimed.Floor;
        }

        var along = new WorldPosition(
            shooter.World.X + (Math.Sign(x) * WorldUnits.PerTile),
            shooter.World.Y + (Math.Sign(y) * WorldUnits.PerTile)
        );
        return At(maps, shooter.Map, along.ToTile()) == FloorTiles.Bridge ? Raised : Ground;
    }

    /// <summary>
    /// Whether two places of one map are close in height enough to fight, talk or pick up: the same floor, or
    /// the lower one stands on stairs.
    /// </summary>
    public static bool Meet(MapCatalog maps, in Position first, in Position second)
    {
        if (first.Floor == second.Floor)
        {
            return true;
        }

        ref readonly var lower = ref first.Floor == Ground ? ref first : ref second;
        return (At(maps, lower.Map, lower.Tile) & FloorTiles.Stairs) != 0;
    }
}
