namespace CryBits.Editor.Panels.Definitions.Fields;

/// <summary>Which columns of a row name a map cell.</summary>
internal static class TileColumns
{
    public const string Map = "Map";

    public static bool IsX(string name) => name is "Position.X" or "TileX";

    public static bool IsY(string name) => name is "Position.Y" or "TileY";
}
