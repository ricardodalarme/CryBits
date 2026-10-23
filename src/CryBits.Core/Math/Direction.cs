namespace CryBits.Core.Math;

/// <summary>
/// A cardinal facing direction.
/// </summary>
/// <remarks>
/// <see cref="None"/> is the zero value so that <see langword="default"/> is a meaningful "no
/// direction" instead of an out-of-range direction. The Y axis grows downward, so
/// <see cref="Up"/> decreases Y and <see cref="Down"/> increases it.
/// </remarks>
public enum Direction
{
    /// <summary>No direction.</summary>
    None = 0,

    /// <summary>Negative Y.</summary>
    Up = 1,

    /// <summary>Positive X.</summary>
    Right = 2,

    /// <summary>Positive Y.</summary>
    Down = 3,

    /// <summary>Negative X.</summary>
    Left = 4,
}
