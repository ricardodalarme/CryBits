using CryBits.Content.Assets;
using CryBits.Rendering.DrawLists;

namespace CryBits.Rendering.Animation;

/// <summary>
/// Resolves an asset animation frame at a tick using the authored frame durations.
/// </summary>
/// <remarks>
/// Animated map tiles and animated character sheets share the same clock tick, so water, torches and
/// characters advance in step regardless of frame rate.
/// </remarks>
public static class AnimationFrameResolver
{
    /// <summary>Resolves the frame of an animated asset at a tick.</summary>
    /// <param name="asset">The asset whose frames play.</param>
    /// <param name="tick">The shared animation clock tick.</param>
    /// <returns>The source rectangle, or <see langword="null"/> when the asset has no frames.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="asset"/> is <see langword="null"/>.</exception>
    public static RectF? Resolve(AssetDescriptor asset, ulong tick)
    {
        ArgumentNullException.ThrowIfNull(asset);

        if (asset.Frames.IsDefaultOrEmpty)
        {
            return null;
        }

        ulong total = 0;
        foreach (AnimationFrame frame in asset.Frames)
        {
            total += (ulong)frame.DurationTicks;
        }

        if (total == 0)
        {
            return null;
        }

        ulong remaining = tick % total;
        foreach (AnimationFrame frame in asset.Frames)
        {
            if (remaining < (ulong)frame.DurationTicks)
            {
                return new RectF(frame.X, frame.Y, frame.Width, frame.Height);
            }

            remaining -= (ulong)frame.DurationTicks;
        }

        AnimationFrame last = asset.Frames[^1];
        return new RectF(last.X, last.Y, last.Width, last.Height);
    }
}
