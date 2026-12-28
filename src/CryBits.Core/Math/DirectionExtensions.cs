namespace CryBits.Core.Math;

/// <summary>
/// Arithmetic helpers for <see cref="Direction"/>.
/// </summary>
public static class DirectionExtensions
{
    /// <summary>Gets the one-tile delta that steps in this direction.</summary>
    /// <param name="direction">The direction to step in.</param>
    /// <returns>The tile delta, or <see cref="TilePosition.Zero"/> for <see cref="Direction.None"/> and unknown values.</returns>
    public static TilePosition Delta(this Direction direction) =>
        direction switch
        {
            Direction.Up => new TilePosition(0, -1),
            Direction.Right => new TilePosition(1, 0),
            Direction.Down => new TilePosition(0, 1),
            Direction.Left => new TilePosition(-1, 0),
            _ => TilePosition.Zero,
        };

    /// <summary>Gets the direction that points the opposite way.</summary>
    /// <param name="direction">The direction to reverse.</param>
    /// <returns>The opposite cardinal direction, or <see cref="Direction.None"/> for <see cref="Direction.None"/> and unknown values.</returns>
    public static Direction Opposite(this Direction direction) =>
        direction switch
        {
            Direction.Up => Direction.Down,
            Direction.Right => Direction.Left,
            Direction.Down => Direction.Up,
            Direction.Left => Direction.Right,
            _ => Direction.None,
        };

    /// <summary>Determines whether a direction is one of the four cardinals.</summary>
    /// <param name="direction">The direction to test.</param>
    /// <returns><see langword="true"/> for <see cref="Direction.Up"/>, <see cref="Direction.Right"/>, <see cref="Direction.Down"/>, and <see cref="Direction.Left"/>.</returns>
    public static bool IsCardinal(this Direction direction) =>
        direction is Direction.Up or Direction.Right or Direction.Down or Direction.Left;
}
