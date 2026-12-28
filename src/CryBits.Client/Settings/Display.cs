namespace CryBits.Client.Settings;

/// <summary>
/// How large the world and the interface are drawn in a window. Both factors are whole numbers, so art
/// pixels and font pixels always cover the same number of screen pixels.
/// </summary>
public static class Display
{
    /// <summary>The smallest canvas the default screens are laid out for.</summary>
    public const int CanvasWidth = 960;

    /// <summary>The height of <see cref="CanvasWidth"/>.</summary>
    public const int CanvasHeight = 540;

    /// <summary>The smallest scale preference a player can choose.</summary>
    public const int MinimumInterfaceScale = 1;

    /// <summary>The largest scale preference a player can choose.</summary>
    public const int MaximumInterfaceScale = 2;

    /// <summary>Screen pixels per interface unit: 1 at 720p, 2 at 1080p and 1440p, 4 at 4K.</summary>
    /// <param name="width">The window width.</param>
    /// <param name="height">The window height.</param>
    /// <param name="preference">A user preference factor from 1 to 2; values outside are clamped.</param>
    public static int InterfaceScale(int width, int height, int preference = 1)
    {
        var baseScale = Math.Max(1, Math.Min(width / CanvasWidth, height / CanvasHeight));
        return baseScale * Math.Clamp(preference, MinimumInterfaceScale, MaximumInterfaceScale);
    }

    /// <summary>
    /// Screen pixels per art pixel, keeping about 20 by 11 tiles in view: with 32 pixel tiles that is 2 at
    /// 720p, 3 at 1080p and 4 at 1440p.
    /// </summary>
    /// <param name="width">The window width.</param>
    /// <param name="height">The window height.</param>
    /// <param name="tileSize">The side of one tile, in art pixels.</param>
    public static int WorldScale(int width, int height, int tileSize = 32) =>
        Math.Max(1, Math.Min(width / (20 * tileSize), height * 4 / (45 * tileSize)));
}
