using CryBits.Content.Assets;

namespace CryBits.Rendering.Animation;

/// <summary>Finds the hand and head of a character for the picture it is showing.</summary>
public static class SheetAnchors
{
    /// <summary>
    /// Where a place is on a picture. A picture without its own takes the standing picture of the same
    /// direction; a sheet with neither gives a guess, so held things show before anything is set.
    /// </summary>
    /// <param name="asset">The body sheet.</param>
    /// <param name="frame">The picture it shows.</param>
    /// <param name="direction">The zero-based direction row it shows.</param>
    /// <param name="point">The place.</param>
    /// <returns>Pixels from the picture's top left.</returns>
    public static (int X, int Y) On(AssetDescriptor asset, AnimationFrame frame, int direction, AnchorPoint point)
    {
        ArgumentNullException.ThrowIfNull(asset);
        if (asset.SpriteSheet is { } sheet)
        {
            if (sheet.AnchorOn(frame, point) is { } set)
            {
                return set;
            }

            if (sheet.TryGetAnimation(SpriteSheetDefinition.IdleAnimationName, out var idle))
            {
                var standing = asset.Frames[idle!.FrameIndices[direction * idle.FramesPerDirection(sheet.Directions)]];
                if (sheet.AnchorOn(standing, point) is { } rest)
                {
                    return rest;
                }
            }
        }

        if (point == AnchorPoint.Head)
        {
            return (frame.Width / 2, frame.Height / 6);
        }

        var left = FacesLeft(DirectionsOf(asset), direction);
        return (frame.Width * (left ? 1 : 3) / 4, frame.Height * 2 / 3);
    }

    /// <summary>
    /// How many directions a picture draws: a sheet that was never cut is a 3x4 walk, and a plain
    /// image is one.
    /// </summary>
    /// <param name="asset">The picture.</param>
    public static SpriteSheetDirections DirectionsOf(AssetDescriptor asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        return asset.SpriteSheet?.Directions
            ?? (asset.Kind == AssetKind.SpriteSheet ? SpriteSheetDirections.Four : SpriteSheetDirections.One);
    }

    /// <summary>Whether a direction row faces left, where a single held picture is flipped.</summary>
    /// <param name="directions">The body sheet's direction count.</param>
    /// <param name="direction">The zero-based row.</param>
    public static bool FacesLeft(SpriteSheetDirections directions, int direction) =>
        directions switch
        {
            SpriteSheetDirections.Four => direction == 3,
            SpriteSheetDirections.Eight => direction > 4,
            _ => false,
        };
}
