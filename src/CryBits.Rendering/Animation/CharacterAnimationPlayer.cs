using CryBits.Content.Assets;
using CryBits.Core.Math;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Views;

namespace CryBits.Rendering.Animation;

/// <summary>
/// Chooses the character animation that matches an entity's replicated state.
/// </summary>
/// <remarks>
/// The server sends what an entity is doing — movement, health, facing and events — never a frame.
/// This selector turns those facts into an animation name; <see cref="CharacterAnimationPlayer"/>
/// then resolves the frame from the sprite sheet definition and the shared tick clock.
/// </remarks>
public static class CharacterAnimationSelector
{
    /// <summary>Chooses the animation for an entity from its replicated state.</summary>
    /// <param name="entity">The entity to animate.</param>
    /// <param name="asset">The entity's sprite sheet asset descriptor.</param>
    /// <param name="cue">A transient event animation, when one is active for the entity.</param>
    /// <param name="tick">The shared animation clock tick.</param>
    /// <returns>The animation to play.</returns>
    public static CharacterAnimation Select(
        ReplicaEntity entity,
        AssetDescriptor asset,
        CharacterAnimationCue? cue = null,
        ulong tick = 0)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(asset);

        CharacterAnimation state = BaseState(entity);
        if (state == CharacterAnimation.Death)
        {
            return CharacterAnimation.Death;
        }

        if (asset.SpriteSheet is { } sheet)
        {
            cue = Playable(sheet, cue);
        }

        if (cue is { } active
            && active.Animation != CharacterAnimation.Idle
            && IsCueActive(asset, active, tick))
        {
            return active.Animation;
        }

        return state;
    }

    /// <summary>The cue a sheet can show: one it has no clip for must not hide what it is doing.</summary>
    /// <param name="sheet">The sprite sheet definition.</param>
    /// <param name="cue">The cue the events started.</param>
    /// <returns>
    /// The cue, the attack it interrupted when the sheet cannot show the hit, or <see langword="null"/>.
    /// </returns>
    public static CharacterAnimationCue? Playable(SpriteSheetDefinition sheet, CharacterAnimationCue? cue)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        if (cue is not { } wanted || sheet.TryGetAnimation(CharacterAnimationNames.NameOf(wanted.Animation), out _))
        {
            return cue;
        }

        return wanted is { Animation: CharacterAnimation.Hurt, AttackStartTick: { } start }
            && sheet.TryGetAnimation(CharacterAnimationNames.Attack, out _)
                ? new CharacterAnimationCue(CharacterAnimation.Attack, start)
                : null;
    }

    /// <summary>Chooses the animation implied by replicated movement and vitals.</summary>
    /// <param name="entity">The entity to inspect.</param>
    /// <returns>The state animation without a transient event cue.</returns>
    public static CharacterAnimation BaseState(ReplicaEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);

        if (entity.Vitals.MaxHp > 0 && entity.Vitals.Hp <= 0)
        {
            return CharacterAnimation.Death;
        }

        if (entity.Movement is { Moving: true } movement)
        {
            return movement.Pace == MovementPace.Run ? CharacterAnimation.Run : CharacterAnimation.Walk;
        }

        return CharacterAnimation.Idle;
    }

    /// <summary>Returns whether a one-shot cue is still playing at a tick.</summary>
    /// <param name="asset">The entity's sprite sheet asset descriptor.</param>
    /// <param name="cue">The cue to test.</param>
    /// <param name="tick">The shared animation clock tick.</param>
    /// <returns><see langword="true"/> when the cue's first cycle has not finished.</returns>
    public static bool IsCueActive(AssetDescriptor asset, CharacterAnimationCue cue, ulong tick)
    {
        ArgumentNullException.ThrowIfNull(asset);

        if (asset.SpriteSheet is not { } sheet)
        {
            return false;
        }

        if (!TryResolveClip(sheet, cue.Animation, out SpriteSheetAnimation? clip))
        {
            return false;
        }

        int duration = TotalDurationTicks(asset, clip!, sheet.Directions);
        if (duration <= 0)
        {
            return false;
        }

        if (tick < cue.StartTick)
        {
            return false;
        }

        return tick - cue.StartTick < (ulong)duration;
    }

    /// <summary>Resolves a clip by animation name, falling back to idle when missing.</summary>
    /// <param name="sheet">The sprite sheet definition.</param>
    /// <param name="animation">The desired animation.</param>
    /// <param name="clip">The resolved clip, or <see langword="null"/> when the sheet has neither clip nor idle.</param>
    /// <returns><see langword="true"/> when a clip was resolved.</returns>
    public static bool TryResolveClip(
        SpriteSheetDefinition sheet,
        CharacterAnimation animation,
        out SpriteSheetAnimation? clip)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        if (sheet.TryGetAnimation(CharacterAnimationNames.NameOf(animation), out clip))
        {
            return true;
        }

        return sheet.TryGetAnimation(CharacterAnimationNames.Idle, out clip);
    }

    /// <summary>Gets the number of ticks one direction of a clip lasts.</summary>
    /// <param name="asset">The asset that owns the clip's frames.</param>
    /// <param name="clip">The clip to measure.</param>
    /// <param name="directions">The sheet's direction count.</param>
    /// <returns>
    /// The longest direction duration in ticks, which bounds a one-shot cue when directions use
    /// different frame durations.
    /// </returns>
    public static int TotalDurationTicks(
        AssetDescriptor asset,
        SpriteSheetAnimation clip,
        SpriteSheetDirections directions)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(clip);

        int directionCount = (int)directions;
        int perDirection = clip.FramesPerDirection(directions);
        var longest = 0;
        for (var direction = 0; direction < directionCount; direction++)
        {
            var total = 0;
            for (var frame = 0; frame < perDirection; frame++)
            {
                int index = clip.FrameIndices[(direction * perDirection) + frame];
                int duration = clip.FrameTicks ?? asset.Frames[index].DurationTicks;
                total = total > int.MaxValue - duration ? int.MaxValue : total + duration;
            }

            longest = Math.Max(longest, total);
        }

        return longest;
    }
}

/// <summary>
/// Resolves the source frame rectangle an entity should draw at a shared tick.
/// </summary>
/// <remarks>
/// Walk and run cycles advance by the distance covered, not by wall time, so the feet keep pace with
/// the movement speed from the game rules. Idle, attack, cast, hurt and death use the shared tick
/// clock and each clip's authored frame durations. Legacy 3×4 sheets without a definition keep the
/// original facing row and idle/step fallback.
/// </remarks>
public static class CharacterAnimationPlayer
{
    private const int LegacyColumns = 3;
    private const int LegacyRows = 4;

    /// <summary>Resolves the source rectangle of an entity's current animation frame.</summary>
    /// <param name="entity">The entity to animate.</param>
    /// <param name="asset">The entity's sprite sheet asset descriptor.</param>
    /// <param name="cue">A transient event animation, when one is active for the entity.</param>
    /// <param name="tick">The shared animation clock tick.</param>
    /// <param name="shown">The world position the entity is drawn at.</param>
    /// <param name="worldUnitsPerPixel">How many world units one art pixel covers.</param>
    /// <returns>
    /// The source rectangle, or <see langword="null"/> for an asset that is not a drawable sheet.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="entity"/> or <paramref name="asset"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="worldUnitsPerPixel"/> is not positive.</exception>
    public static RectF? ResolveFrame(
        ReplicaEntity entity,
        AssetDescriptor asset,
        CharacterAnimationCue? cue,
        ulong tick,
        WorldPosition shown,
        int worldUnitsPerPixel) =>
        ResolveFrame(entity, asset, cue, tick, shown, worldUnitsPerPixel, out _);

    /// <summary>Resolves the source rectangle of an entity's current animation frame, and its flip.</summary>
    /// <param name="entity">The entity to animate.</param>
    /// <param name="asset">The entity's sprite sheet asset descriptor.</param>
    /// <param name="cue">A transient event animation, when one is active for the entity.</param>
    /// <param name="tick">The shared animation clock tick.</param>
    /// <param name="shown">The world position the entity is drawn at.</param>
    /// <param name="worldUnitsPerPixel">How many world units one art pixel covers.</param>
    /// <param name="mirrored">Whether the frame is drawn flipped left to right.</param>
    /// <returns>
    /// The source rectangle, or <see langword="null"/> for an asset that is not a drawable sheet.
    /// </returns>
    public static RectF? ResolveFrame(
        ReplicaEntity entity,
        AssetDescriptor asset,
        CharacterAnimationCue? cue,
        ulong tick,
        WorldPosition shown,
        int worldUnitsPerPixel,
        out bool mirrored)
    {
        mirrored = false;
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(worldUnitsPerPixel);

        if (asset.SpriteSheet is not { } sheet)
        {
            return LegacyFrame(entity, asset, shown, worldUnitsPerPixel);
        }

        cue = CharacterAnimationSelector.Playable(sheet, cue);
        CharacterAnimation animation = CharacterAnimationSelector.Select(entity, asset, cue, tick);
        if (!CharacterAnimationSelector.TryResolveClip(sheet, animation, out SpriteSheetAnimation? clip))
        {
            return null;
        }

        int direction = DirectionIndex(sheet.Directions, entity);
        int framesPerDirection = clip!.FramesPerDirection(sheet.Directions);
        int frame = IsMovement(animation)
            ? MovementFrame(asset, clip, direction, framesPerDirection, entity, shown, worldUnitsPerPixel)
            : TimedFrame(asset, clip, direction, animation, cue, tick);

        int frameIndex = clip.FrameIndices[(direction * framesPerDirection) + frame];
        AnimationFrame source = asset.Frames[frameIndex];
        mirrored = source.Mirrored;
        return new RectF(source.X, source.Y, source.Width, source.Height);
    }

    /// <summary>Gets the direction row a heading or facing maps to for a sheet.</summary>
    /// <param name="directions">The sheet's direction count.</param>
    /// <param name="entity">The entity whose heading or facing is used.</param>
    /// <returns>The zero-based direction row.</returns>
    public static int DirectionIndex(SpriteSheetDirections directions, ReplicaEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);

        return directions switch
        {
            SpriteSheetDirections.One => 0,
            SpriteSheetDirections.Four => FourDirection(entity),
            SpriteSheetDirections.Eight => EightDirection(entity),
            _ => 0,
        };
    }

    private static int FourDirection(ReplicaEntity entity)
    {
        if (entity.Movement is { Heading: > 0 and <= 64 } movement)
        {
            // Headings are 1..64 clockwise from right; round to the nearest 90-degree row, ties
            // advancing clockwise, then map right/down/left/up onto the sheet's row order.
            int sector = ((movement.Heading - 1) + 8) / 16 % 4;
            return (sector + 1) % 4;
        }

        return entity.Position.Facing switch
        {
            Direction.Up => 0,
            Direction.Right => 1,
            Direction.Down => 2,
            Direction.Left => 3,
            _ => 2,
        };
    }

    private static int EightDirection(ReplicaEntity entity)
    {
        if (entity.Movement is { Heading: > 0 and <= 64 } movement)
        {
            // Headings are 1..64 clockwise from right; the wheel is clockwise from up. Add half a
            // sector before dividing so a heading picks the nearest 45-degree row, not the one below.
            int sector = ((movement.Heading - 1) + 4) / 8 % 8;
            return (sector + 2) % 8;
        }

        return entity.Position.Facing switch
        {
            Direction.Up => 0,
            Direction.Right => 2,
            Direction.Down => 4,
            Direction.Left => 6,
            _ => 4,
        };
    }

    private static bool IsMovement(CharacterAnimation animation) =>
        animation is CharacterAnimation.Walk or CharacterAnimation.Run;

    private static int MovementFrame(
        AssetDescriptor asset,
        SpriteSheetAnimation clip,
        int direction,
        int framesPerDirection,
        ReplicaEntity entity,
        WorldPosition shown,
        int worldUnitsPerPixel)
    {
        int firstFrame = clip.FrameIndices[direction * framesPerDirection];
        AnimationFrame source = asset.Frames[firstFrame];
        int stepUnits = Math.Max(1, source.Width * worldUnitsPerPixel / 2);
        long distance = entity.TravelDistanceAt(shown);
        return (int)((distance / stepUnits) % framesPerDirection);
    }

    private static int TimedFrame(
        AssetDescriptor asset,
        SpriteSheetAnimation clip,
        int direction,
        CharacterAnimation animation,
        CharacterAnimationCue? cue,
        ulong tick)
    {
        ulong elapsed = tick;
        if (cue is { } active
            && active.Animation == animation
            && CharacterAnimationSelector.IsCueActive(asset, active, tick))
        {
            elapsed = tick - active.StartTick;
        }

        return PictureAt(asset, clip, direction, elapsed);
    }

    /// <summary>Gets which picture of one direction of a clip shows after a time on the shared clock.</summary>
    /// <param name="asset">The asset that owns the clip's frames.</param>
    /// <param name="clip">The clip.</param>
    /// <param name="direction">The zero-based direction row.</param>
    /// <param name="elapsed">The ticks since the clip started.</param>
    /// <returns>
    /// The zero-based picture within the direction. A clip that does not repeat stays on its last one.
    /// </returns>
    public static int PictureAt(AssetDescriptor asset, SpriteSheetAnimation clip, int direction, ulong elapsed)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(clip);
        ArgumentNullException.ThrowIfNull(asset.SpriteSheet);

        int framesPerDirection = clip.FramesPerDirection(asset.SpriteSheet.Directions);
        int total = 0;
        for (var frame = 0; frame < framesPerDirection; frame++)
        {
            int index = clip.FrameIndices[(direction * framesPerDirection) + frame];
            int duration = clip.FrameTicks ?? asset.Frames[index].DurationTicks;
            total = total > int.MaxValue - duration ? int.MaxValue : total + duration;
        }

        if (total <= 0)
        {
            return 0;
        }

        if (clip.Loop)
        {
            elapsed %= (ulong)total;
        }
        else if (elapsed >= (ulong)total)
        {
            return framesPerDirection - 1;
        }

        var remaining = (long)elapsed;
        for (var frame = 0; frame < framesPerDirection; frame++)
        {
            int index = clip.FrameIndices[(direction * framesPerDirection) + frame];
            int duration = clip.FrameTicks ?? asset.Frames[index].DurationTicks;
            if (remaining < duration)
            {
                return frame;
            }

            remaining -= duration;
        }

        return framesPerDirection - 1;
    }

    private static RectF? LegacyFrame(
        ReplicaEntity entity,
        AssetDescriptor asset,
        WorldPosition shown,
        int worldUnitsPerPixel)
    {
        if (asset.Kind != AssetKind.SpriteSheet
            || asset.Width % LegacyColumns != 0
            || asset.Height % LegacyRows != 0)
        {
            return null;
        }

        int width = asset.Width / LegacyColumns;
        int height = asset.Height / LegacyRows;
        int row = DirectionIndex(SpriteSheetDirections.Four, entity);
        CharacterAnimation animation = CharacterAnimationSelector.BaseState(entity);
        int column = 0;
        if (animation is CharacterAnimation.Walk or CharacterAnimation.Run)
        {
            // Keep the original two-step legacy cycle while new sheets use named clips.
            var stepUnits = Math.Max(1, width * worldUnitsPerPixel / 2);
            long distance = entity.TravelDistanceAt(shown);
            column = 1 + (int)((distance / stepUnits) & 1);
        }

        return new RectF(column * width, row * height, width, height);
    }
}
