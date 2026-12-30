using CryBits.Content.Maps;
using CryBits.Core.Math;

namespace CryBits.Editor.Panels.Maps;

// Choices and formats that more than one panel of the module shows.
internal static class MapText
{
    public const int LargestSide = 1024;

    public static readonly IReadOnlyList<Direction> Directions =
    [
        Direction.None,
        Direction.Up,
        Direction.Right,
        Direction.Down,
        Direction.Left,
    ];

    public static string Number(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static string Short(Guid id) => id.ToString("D")[..8];

    public static TilePosition OriginOf(MapDefinition definition) =>
        definition.Bounds.IsEmpty ? TilePosition.Zero : new TilePosition(definition.Bounds.X, definition.Bounds.Y);

    public static int IndexOfChoice<T>(IReadOnlyList<T> choices, T value)
    {
        for (var index = 0; index < choices.Count; index++)
        {
            if (EqualityComparer<T>.Default.Equals(choices[index], value))
            {
                return index;
            }
        }

        return -1;
    }
}
