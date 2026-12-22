using System.Collections.Immutable;

namespace CryBits.Content.Assets;

/// <summary>The number of facing directions a sprite sheet declares.</summary>
/// <remarks>
/// A one-direction sheet repeats the same frames for every facing. A four-direction sheet orders
/// frames up, right, down and left. An eight-direction sheet orders frames clockwise from up:
/// up, up-right, right, down-right, down, down-left, left and up-left.
/// </remarks>
public enum SpriteSheetDirections : byte
{
    /// <summary>One facing shared by every direction.</summary>
    One = 1,

    /// <summary>Four cardinal facings: up, right, down and left.</summary>
    Four = 4,

    /// <summary>Eight compass facings, clockwise from up.</summary>
    Eight = 8,
}

/// <summary>
/// One named animation of a sprite sheet.
/// </summary>
/// <remarks>
/// <see cref="FrameIndices"/> addresses <see cref="AssetDescriptor.Frames"/> in direction-major
/// order: all frames of direction zero, then all frames of direction one, and so on. Every direction
/// therefore has the same number of frames, and that count is the length divided by the sheet's
/// direction count.
/// </remarks>
public sealed record SpriteSheetAnimation
{
    /// <summary>Creates a named animation.</summary>
    /// <param name="name">The animation name, such as <c>idle</c> or <c>walk</c>.</param>
    /// <param name="frameIndices">Indices into the sheet's frames in direction-major order.</param>
    /// <param name="loop">Whether the animation repeats after its last frame.</param>
    /// <param name="frameTicks">
    /// The number of ticks every frame lasts, or <see langword="null"/> to use each frame's own
    /// <see cref="AnimationFrame.DurationTicks"/>.
    /// </param>
    /// <exception cref="ArgumentException">
    /// <paramref name="name"/> is empty, <paramref name="frameIndices"/> is empty, or an index is
    /// negative.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="frameTicks"/> is not positive.</exception>
    public SpriteSheetAnimation(
        string name,
        ImmutableArray<int> frameIndices,
        bool loop,
        int? frameTicks = null)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("A sprite sheet animation requires a non-empty name.", nameof(name));
        }

        if (frameIndices.IsDefaultOrEmpty)
        {
            throw new ArgumentException(
                "A sprite sheet animation requires at least one frame index.",
                nameof(frameIndices));
        }

        if (frameTicks is <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(frameTicks),
                frameTicks,
                "An animation frame duration must be positive.");
        }

        foreach (var index in frameIndices)
        {
            if (index < 0)
            {
                throw new ArgumentException(
                    "A sprite sheet animation frame index must not be negative.",
                    nameof(frameIndices));
            }
        }

        Name = name;
        FrameIndices = frameIndices;
        Loop = loop;
        FrameTicks = frameTicks;
    }

    /// <summary>The animation name, such as <c>idle</c> or <c>walk</c>.</summary>
    public string Name { get; }

    /// <summary>Indices into the sheet's frames in direction-major order.</summary>
    public ImmutableArray<int> FrameIndices { get; }

    /// <summary>Whether the animation repeats after its last frame.</summary>
    public bool Loop { get; }

    /// <summary>
    /// The number of ticks every frame lasts, or <see langword="null"/> to use each frame's own
    /// duration.
    /// </summary>
    public int? FrameTicks { get; }

    /// <summary>Gets how many frames this animation plays in each direction.</summary>
    /// <param name="directions">The sheet's direction count.</param>
    /// <returns>The number of frames per direction.</returns>
    /// <exception cref="ArgumentException">The frame list does not divide evenly by the directions.</exception>
    public int FramesPerDirection(SpriteSheetDirections directions)
    {
        int count = (int)directions;
        if ((int)directions <= 0 || FrameIndices.Length % count != 0)
        {
            throw new ArgumentException(
                "An animation must repeat the same number of frames in every direction.",
                nameof(directions));
        }

        return FrameIndices.Length / count;
    }
}

/// <summary>
/// Named animations of one sprite sheet asset.
/// </summary>
/// <remarks>
/// The definition is pure metadata carried by an <see cref="AssetDescriptor"/>. Legacy sheets that
/// predate the definition simply have no <see cref="AssetDescriptor.SpriteSheet"/>, and renderers
/// fall back to their idle frame and nearest direction.
/// </remarks>
public sealed record SpriteSheetDefinition
{
    /// <summary>The animation name every sprite sheet uses for resting and as its fallback.</summary>
    /// <remarks>
    /// Every sheet requires an animation with this name so a missing clip always has a defined
    /// fallback and a renderer never has to draw the whole sheet as one sprite.
    /// </remarks>
    public const string IdleAnimationName = "idle";

    /// <summary>Creates a sprite sheet definition.</summary>
    /// <param name="directions">The number of directions the sheet declares.</param>
    /// <param name="animations">The named animations. Names must be unique and non-empty.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="directions"/> is not defined, <paramref name="animations"/> is empty, a name
    /// repeats, no animation is named <see cref="IdleAnimationName"/>, or an animation does not
    /// divide evenly by the directions.
    /// </exception>
    public SpriteSheetDefinition(
        SpriteSheetDirections directions,
        ImmutableArray<SpriteSheetAnimation> animations)
    {
        if (!Enum.IsDefined(directions))
        {
            throw new ArgumentException(
                FormattableString.Invariant($"The sprite sheet direction count '{directions}' is not defined."),
                nameof(directions));
        }

        if (animations.IsDefaultOrEmpty)
        {
            throw new ArgumentException(
                "A sprite sheet definition requires at least one named animation.",
                nameof(animations));
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        int directionCount = (int)directions;
        foreach (var animation in animations)
        {
            if (animation is null)
            {
                throw new ArgumentException(
                    "A sprite sheet definition cannot contain a null animation.",
                    nameof(animations));
            }

            if (!names.Add(animation.Name))
            {
                throw new ArgumentException(
                    FormattableString.Invariant($"The animation name '{animation.Name}' is declared twice."),
                    nameof(animations));
            }

            if (animation.FrameIndices.Length % directionCount != 0)
            {
                throw new ArgumentException(
                    FormattableString.Invariant(
                        $"The animation '{animation.Name}' declares {animation.FrameIndices.Length} frames, which does not divide evenly into {directionCount} directions."),
                    nameof(animations));
            }
        }

        if (!names.Contains(IdleAnimationName))
        {
            throw new ArgumentException(
                FormattableString.Invariant(
                    $"A sprite sheet definition requires an animation named '{IdleAnimationName}'."),
                nameof(animations));
        }

        Directions = directions;
        Animations = animations;
    }

    /// <summary>The number of directions the sheet declares.</summary>
    public SpriteSheetDirections Directions { get; }

    /// <summary>The named animations, in authored order.</summary>
    public ImmutableArray<SpriteSheetAnimation> Animations { get; }

    /// <summary>Looks up a named animation.</summary>
    /// <param name="name">The animation name.</param>
    /// <param name="animation">The matching animation, or <see langword="null"/> when absent.</param>
    /// <returns><see langword="true"/> when the name exists.</returns>
    public bool TryGetAnimation(string name, out SpriteSheetAnimation? animation)
    {
        foreach (var candidate in Animations)
        {
            if (string.Equals(candidate.Name, name, StringComparison.Ordinal))
            {
                animation = candidate;
                return true;
            }
        }

        animation = null;
        return false;
    }

    /// <summary>Validates that every frame index refers to an existing sheet frame.</summary>
    /// <param name="frameCount">The number of frames on the owning asset.</param>
    /// <exception cref="ArgumentException">An animation references a frame outside the sheet.</exception>
    public void ValidateFrames(int frameCount)
    {
        if (frameCount <= 0)
        {
            throw new ArgumentException(
                "A sprite sheet definition requires at least one sheet frame.",
                nameof(frameCount));
        }

        foreach (var animation in Animations)
        {
            foreach (var index in animation.FrameIndices)
            {
                if (index >= frameCount)
                {
                    throw new ArgumentException(
                        FormattableString.Invariant(
                            $"The animation '{animation.Name}' references frame {index}, but the sheet has only {frameCount} frames."),
                        nameof(frameCount));
                }
            }
        }
    }
}
