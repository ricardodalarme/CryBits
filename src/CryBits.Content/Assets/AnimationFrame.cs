namespace CryBits.Content.Assets;

/// <summary>
/// One frame of an animation inside an atlas texture.
/// </summary>
/// <param name="X">The left pixel coordinate of the frame.</param>
/// <param name="Y">The top pixel coordinate of the frame.</param>
/// <param name="Width">The frame width in pixels.</param>
/// <param name="Height">The frame height in pixels.</param>
/// <param name="Mirrored">Whether the picture is drawn flipped left to right.</param>
/// <param name="DurationTicks">The number of simulation ticks the frame is displayed.</param>
public readonly record struct AnimationFrame(
    int X,
    int Y,
    int Width,
    int Height,
    int DurationTicks,
    bool Mirrored = false
);
