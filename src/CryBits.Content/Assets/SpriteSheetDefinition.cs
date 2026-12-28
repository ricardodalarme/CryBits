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

/// <summary>What happens when an animation reaches a marked step.</summary>
public enum AnimationMarkKind : byte
{
    /// <summary>The blow lands: the game shows the damage from here on.</summary>
    Hit = 0,

    /// <summary>A sound plays, such as a footstep.</summary>
    Sound = 1,

    /// <summary>A visual effect starts on the character.</summary>
    Effect = 2,
}

/// <summary>Something that happens at one step of an animation, in every direction.</summary>
/// <param name="Step">The step, from 0.</param>
/// <param name="Kind">What happens.</param>
/// <param name="Reference">
/// The sound asset or the visual effect. Empty for a hit, and for a sound means the step sound of the map.
/// </param>
public readonly record struct AnimationMark(int Step, AnimationMarkKind Kind, Guid Reference = default);

/// <summary>A place on a character that something can be drawn at.</summary>
public enum AnchorPoint : byte
{
    /// <summary>No place: a layer drawn picture by picture over the body.</summary>
    None = 0,

    /// <summary>The hand, for weapons and tools.</summary>
    Hand = 1,

    /// <summary>The head, for hats and helmets.</summary>
    Head = 2,
}

/// <summary>Where a place is on one picture of a sheet.</summary>
/// <remarks>
/// A picture is named by where it is cut from and whether it is flipped, so the place stays with it
/// however animations are put together.
/// </remarks>
/// <param name="PictureX">The left edge of the picture on the sheet.</param>
/// <param name="PictureY">The top edge of the picture on the sheet.</param>
/// <param name="Mirrored">Whether the picture is the flipped one.</param>
/// <param name="Point">Which place.</param>
/// <param name="X">Pixels from the left of the picture, as it shows.</param>
/// <param name="Y">Pixels from the top of the picture.</param>
public readonly record struct SheetAnchor(int PictureX, int PictureY, bool Mirrored, AnchorPoint Point, int X, int Y);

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
    /// <param name="next">
    /// The animation that follows when this one, not repeating, has ended; <see langword="null"/> for none.
    /// </param>
    /// <param name="marks">What happens at which step.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="name"/> is empty, <paramref name="frameIndices"/> is empty, or an index is
    /// negative.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="frameTicks"/> is not positive.</exception>
    public SpriteSheetAnimation(
        string name,
        ImmutableArray<int> frameIndices,
        bool loop,
        int? frameTicks = null,
        string? next = null,
        ImmutableArray<AnimationMark> marks = default
    )
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("A sprite sheet animation requires a non-empty name.", nameof(name));
        }

        if (frameIndices.IsDefaultOrEmpty)
        {
            throw new ArgumentException(
                "A sprite sheet animation requires at least one frame index.",
                nameof(frameIndices)
            );
        }

        if (frameTicks is <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(frameTicks),
                frameTicks,
                "An animation frame duration must be positive."
            );
        }

        foreach (var index in frameIndices)
        {
            if (index < 0)
            {
                throw new ArgumentException(
                    "A sprite sheet animation frame index must not be negative.",
                    nameof(frameIndices)
                );
            }
        }

        foreach (var mark in marks.IsDefault ? [] : marks)
        {
            if (mark.Step < 0 || !Enum.IsDefined(mark.Kind))
            {
                throw new ArgumentException("An animation mark needs a step and a known kind.", nameof(marks));
            }
        }

        Next = string.IsNullOrEmpty(next) ? null : next;
        Marks = marks.IsDefault ? [] : marks;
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

    /// <summary>The animation that follows when this one, not repeating, has ended.</summary>
    public string? Next { get; }

    /// <summary>What happens at which step.</summary>
    public ImmutableArray<AnimationMark> Marks { get; }

    /// <summary>Gets how many frames this animation plays in each direction.</summary>
    /// <param name="directions">The sheet's direction count.</param>
    /// <returns>The number of frames per direction.</returns>
    /// <exception cref="ArgumentException">The frame list does not divide evenly by the directions.</exception>
    public int FramesPerDirection(SpriteSheetDirections directions)
    {
        var count = (int)directions;
        if ((int)directions <= 0 || FrameIndices.Length % count != 0)
        {
            throw new ArgumentException(
                "An animation must repeat the same number of frames in every direction.",
                nameof(directions)
            );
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

    /// <summary>
    /// Whether the game plays an animation of this name by itself. A player starts any other by name.
    /// </summary>
    public static bool IsPlayedByGame(string name) =>
        name is IdleAnimationName or "walk" or "run" or "attack" or "cast" or "hurt" or "death";

    /// <summary>Creates a sprite sheet definition.</summary>
    /// <param name="directions">The number of directions the sheet declares.</param>
    /// <param name="animations">The named animations. Names must be unique and non-empty.</param>
    /// <param name="anchors">Where the hand and head are on the pictures.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="directions"/> is not defined, <paramref name="animations"/> is empty, a name
    /// repeats, no animation is named <see cref="IdleAnimationName"/>, or an animation does not
    /// divide evenly by the directions.
    /// </exception>
    public SpriteSheetDefinition(
        SpriteSheetDirections directions,
        ImmutableArray<SpriteSheetAnimation> animations,
        ImmutableArray<SheetAnchor> anchors = default
    )
    {
        if (!Enum.IsDefined(directions))
        {
            throw new ArgumentException(
                FormattableString.Invariant($"The sprite sheet direction count '{directions}' is not defined."),
                nameof(directions)
            );
        }

        if (animations.IsDefaultOrEmpty)
        {
            throw new ArgumentException(
                "A sprite sheet definition requires at least one named animation.",
                nameof(animations)
            );
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        var directionCount = (int)directions;
        foreach (var animation in animations)
        {
            if (animation is null)
            {
                throw new ArgumentException(
                    "A sprite sheet definition cannot contain a null animation.",
                    nameof(animations)
                );
            }

            if (!names.Add(animation.Name))
            {
                throw new ArgumentException(
                    FormattableString.Invariant($"The animation name '{animation.Name}' is declared twice."),
                    nameof(animations)
                );
            }

            if (animation.FrameIndices.Length % directionCount != 0)
            {
                throw new ArgumentException(
                    FormattableString.Invariant(
                        $"The animation '{animation.Name}' declares {animation.FrameIndices.Length} frames, which does not divide evenly into {directionCount} directions."
                    ),
                    nameof(animations)
                );
            }
        }

        if (!names.Contains(IdleAnimationName))
        {
            throw new ArgumentException(
                FormattableString.Invariant(
                    $"A sprite sheet definition requires an animation named '{IdleAnimationName}'."
                ),
                nameof(animations)
            );
        }

        foreach (var animation in animations)
        {
            if (animation.Next is { } next && !names.Contains(next))
            {
                throw new ArgumentException(
                    FormattableString.Invariant(
                        $"The animation '{animation.Name}' is followed by '{next}', which the sheet does not have."
                    ),
                    nameof(animations)
                );
            }
        }

        foreach (var anchor in anchors.IsDefault ? [] : anchors)
        {
            if (anchor.Point is AnchorPoint.None || !Enum.IsDefined(anchor.Point))
            {
                throw new ArgumentException("An anchor names the hand or the head.", nameof(anchors));
            }
        }

        Directions = directions;
        Animations = animations;
        Anchors = anchors.IsDefault ? [] : anchors;
    }

    /// <summary>The number of directions the sheet declares.</summary>
    public SpriteSheetDirections Directions { get; }

    /// <summary>The named animations, in authored order.</summary>
    public ImmutableArray<SpriteSheetAnimation> Animations { get; }

    /// <summary>Where the hand and head are on the pictures.</summary>
    public ImmutableArray<SheetAnchor> Anchors { get; }

    /// <summary>
    /// Where a place is on a picture. A flipped picture without its own takes the unflipped one, flipped.
    /// </summary>
    /// <param name="frame">The picture.</param>
    /// <param name="point">The place.</param>
    /// <returns>Pixels from the picture's top left, or <see langword="null"/> when not set.</returns>
    public (int X, int Y)? AnchorOn(AnimationFrame frame, AnchorPoint point)
    {
        (int X, int Y)? flipped = null;
        foreach (var anchor in Anchors)
        {
            if (anchor.Point == point && anchor.PictureX == frame.X && anchor.PictureY == frame.Y)
            {
                if (anchor.Mirrored == frame.Mirrored)
                {
                    return (anchor.X, anchor.Y);
                }

                flipped = (frame.Width - anchor.X, anchor.Y);
            }
        }

        return flipped;
    }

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
                nameof(frameCount)
            );
        }

        foreach (var animation in Animations)
        {
            foreach (var index in animation.FrameIndices)
            {
                if (index >= frameCount)
                {
                    throw new ArgumentException(
                        FormattableString.Invariant(
                            $"The animation '{animation.Name}' references frame {index}, but the sheet has only {frameCount} frames."
                        ),
                        nameof(frameCount)
                    );
                }
            }
        }
    }
}
