namespace CryBits.Content.Maps.Tiles;

/// <summary>What a tile offers above and between floors.</summary>
[Flags]
public enum FloorTiles : byte
{
    /// <summary>Only the ground.</summary>
    None = 0,

    /// <summary>A walkway on the raised floor, such as a bridge deck. The ground below keeps its own walls.</summary>
    Bridge = 1,

    /// <summary>A way between the ground and a touching bridge tile.</summary>
    Stairs = 2,
}
