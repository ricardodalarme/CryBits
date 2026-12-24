using CryBits.Content.Assets;

namespace CryBits.Rendering.Animation;

/// <summary>Reads the marks a maker put on the steps of an animation.</summary>
public static class AnimationMarks
{
    /// <summary>The ticks from the start of an attack until the blow lands.</summary>
    /// <param name="asset">The attacker's body sheet.</param>
    /// <param name="direction">The attacker's direction row.</param>
    /// <returns>Zero for a sheet with no marked hit.</returns>
    public static int HitDelayTicks(AssetDescriptor asset, int direction)
    {
        ArgumentNullException.ThrowIfNull(asset);
        if (asset.SpriteSheet is not { } sheet
            || !sheet.TryGetAnimation(CharacterAnimationNames.Attack, out var clip))
        {
            return 0;
        }

        foreach (var mark in clip!.Marks)
        {
            if (mark.Kind != AnimationMarkKind.Hit)
            {
                continue;
            }

            var count = clip.FramesPerDirection(sheet.Directions);
            var ticks = 0;
            for (var step = 0; step < Math.Min(mark.Step, count); step++)
            {
                ticks += clip.FrameTicks ?? asset.Frames[clip.FrameIndices[(direction * count) + step]].DurationTicks;
            }

            return ticks;
        }

        return 0;
    }

    /// <summary>Whether a step was reached between two looks at an animation.</summary>
    /// <param name="step">The marked step.</param>
    /// <param name="before">The step seen last time, or -1 for an animation that has just started.</param>
    /// <param name="now">The step seen now.</param>
    /// <remarks>A step shorter than a frame is not lost, and an animation that started over is followed.</remarks>
    public static bool Reached(int step, int before, int now) =>
        before < 0 ? step <= now
        : now >= before ? step > before && step <= now
        : step > before || step <= now;
}
