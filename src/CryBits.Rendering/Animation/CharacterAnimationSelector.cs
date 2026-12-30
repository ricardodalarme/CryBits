using CryBits.Content.Assets;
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
        IRenderActor entity,
        AssetDescriptor asset,
        CharacterAnimationCue? cue = null,
        ulong tick = 0
    )
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(asset);

        var state = BaseState(entity);
        if (state == CharacterAnimation.Death)
        {
            return CharacterAnimation.Death;
        }

        if (asset.SpriteSheet is { } sheet)
        {
            cue = Playable(sheet, cue);
        }

        if (cue is { } active && active.Animation != CharacterAnimation.Idle && IsCueActive(asset, active, tick))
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

        return
            wanted is { Animation: CharacterAnimation.Hurt, AttackStartTick: { } start }
            && sheet.TryGetAnimation(CharacterAnimationNames.Attack, out _)
            ? wanted with
            {
                Animation = CharacterAnimation.Attack,
                StartTick = start,
                AttackStartTick = null,
            }
            : null;
    }

    /// <summary>Chooses the animation implied by replicated movement and vitals.</summary>
    /// <param name="entity">The entity to inspect.</param>
    /// <returns>The state animation without a transient event cue.</returns>
    public static CharacterAnimation BaseState(IRenderActor entity)
    {
        ArgumentNullException.ThrowIfNull(entity);

        if (entity.IsDead)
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

        if (!TryResolveClip(sheet, cue.Animation, out var clip))
        {
            return false;
        }

        if (tick < cue.StartTick)
        {
            return false;
        }

        // An animation that stays after another one lasts until the entity walks away.
        var (last, elapsed, followed) = Follow(asset, sheet, clip!, tick - cue.StartTick);
        return followed && last.Loop ? !cue.Moved : elapsed < (ulong)TotalDurationTicks(asset, last, sheet.Directions);
    }

    /// <summary>Gets what shows after a time: an animation that ended goes on to its next one.</summary>
    /// <param name="asset">The asset that owns the frames.</param>
    /// <param name="sheet">Its sprite sheet definition.</param>
    /// <param name="clip">The animation that started.</param>
    /// <param name="elapsed">The ticks since it started.</param>
    /// <returns>The animation now showing, the ticks since it started, and whether it is a later one.</returns>
    public static (SpriteSheetAnimation Clip, ulong Elapsed, bool Followed) Follow(
        AssetDescriptor asset,
        SpriteSheetDefinition sheet,
        SpriteSheetAnimation clip,
        ulong elapsed
    )
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(clip);

        // Bounded, so animations that name each other cannot go round for ever.
        var followed = false;
        for (var step = 0; step < sheet.Animations.Length && !clip.Loop && clip.Next is { } name; step++)
        {
            var duration = (ulong)TotalDurationTicks(asset, clip, sheet.Directions);
            if (elapsed < duration || !sheet.TryGetAnimation(name, out var next))
            {
                break;
            }

            (clip, elapsed, followed) = (next!, elapsed - duration, true);
        }

        return (clip, elapsed, followed);
    }

    /// <summary>Gets what an entity is playing at a tick.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="asset">The entity's sprite sheet asset descriptor.</param>
    /// <param name="cue">A transient event animation or the player's own, when there is one.</param>
    /// <param name="tick">The shared animation clock tick.</param>
    /// <returns>The animation, or <see langword="null"/> when the sheet cannot be drawn by name.</returns>
    public static PlayingAnimation? Playing(
        IRenderActor entity,
        AssetDescriptor asset,
        CharacterAnimationCue? cue,
        ulong tick
    )
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(asset);
        if (asset.SpriteSheet is not { } sheet)
        {
            return null;
        }

        cue = Playable(sheet, cue);
        var animation = Select(entity, asset, cue, tick);
        if (!TryResolveClip(sheet, animation, out var clip))
        {
            return null;
        }

        var ofEvent =
            cue is { } active
            && active.Animation == animation
            && animation != CharacterAnimation.Idle
            && IsCueActive(asset, active, tick);
        if (animation is CharacterAnimation.Walk or CharacterAnimation.Run)
        {
            return new PlayingAnimation(clip!, tick, Walking: true);
        }

        if (!ofEvent)
        {
            return new PlayingAnimation(clip!, tick, Walking: false);
        }

        var (shown, elapsed, _) = Follow(asset, sheet, clip!, tick - cue!.Value.StartTick);
        return new PlayingAnimation(shown, elapsed, Walking: false);
    }

    /// <summary>Resolves a clip by animation name, falling back to idle when missing.</summary>
    /// <param name="sheet">The sprite sheet definition.</param>
    /// <param name="animation">The desired animation.</param>
    /// <param name="clip">The resolved clip, or <see langword="null"/> when the sheet has neither clip nor idle.</param>
    /// <returns><see langword="true"/> when a clip was resolved.</returns>
    public static bool TryResolveClip(
        SpriteSheetDefinition sheet,
        CharacterAnimation animation,
        out SpriteSheetAnimation? clip
    )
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
        SpriteSheetDirections directions
    )
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(clip);

        var directionCount = (int)directions;
        var perDirection = clip.FramesPerDirection(directions);
        var longest = 0;
        for (var direction = 0; direction < directionCount; direction++)
        {
            var total = 0;
            for (var frame = 0; frame < perDirection; frame++)
            {
                var index = clip.FrameIndices[(direction * perDirection) + frame];
                var duration = clip.FrameTicks ?? asset.Frames[index].DurationTicks;
                total = total > int.MaxValue - duration ? int.MaxValue : total + duration;
            }

            longest = Math.Max(longest, total);
        }

        return longest;
    }
}
