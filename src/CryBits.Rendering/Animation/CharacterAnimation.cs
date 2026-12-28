using CryBits.Content.Assets;

namespace CryBits.Rendering.Animation;

/// <summary>
/// A character animation a rendered entity can play.
/// </summary>
/// <remarks>
/// The names are the clip names authored on a sprite sheet. A sheet that lacks a clip falls back to
/// <c>idle</c>; a sheet that lacks a direction falls back to the nearest available direction.
/// </remarks>
public enum CharacterAnimation : byte
{
    /// <summary>Standing idle.</summary>
    Idle = 0,

    /// <summary>Walking.</summary>
    Walk = 1,

    /// <summary>Running.</summary>
    Run = 2,

    /// <summary>Attacking once.</summary>
    Attack = 3,

    /// <summary>Casting once.</summary>
    Cast = 4,

    /// <summary>Reacting to a hit.</summary>
    Hurt = 5,

    /// <summary>Dying or dead.</summary>
    Death = 6,
}

/// <summary>The authored clip names of the built-in character animations.</summary>
public static class CharacterAnimationNames
{
    /// <summary>The idle clip name.</summary>
    public const string Idle = "idle";

    /// <summary>The walk clip name.</summary>
    public const string Walk = "walk";

    /// <summary>The run clip name.</summary>
    public const string Run = "run";

    /// <summary>The attack clip name.</summary>
    public const string Attack = "attack";

    /// <summary>The cast clip name.</summary>
    public const string Cast = "cast";

    /// <summary>The hurt clip name.</summary>
    public const string Hurt = "hurt";

    /// <summary>The death clip name.</summary>
    public const string Death = "death";

    /// <summary>Gets the authored clip name of an animation.</summary>
    /// <param name="animation">The animation.</param>
    /// <returns>The lowercase clip name.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="animation"/> is unknown.</exception>
    public static string NameOf(CharacterAnimation animation) =>
        animation switch
        {
            CharacterAnimation.Idle => Idle,
            CharacterAnimation.Walk => Walk,
            CharacterAnimation.Run => Run,
            CharacterAnimation.Attack => Attack,
            CharacterAnimation.Cast => Cast,
            CharacterAnimation.Hurt => Hurt,
            CharacterAnimation.Death => Death,
            _ => throw new ArgumentOutOfRangeException(nameof(animation), animation, "Unknown character animation."),
        };
}

/// <summary>
/// A transient one-shot animation started by a replicated event, such as an attack or hurt reaction.
/// </summary>
/// <param name="Animation">The animation to play.</param>
/// <param name="StartTick">The shared animation clock tick at which it started.</param>
/// <param name="AttackStartTick">
/// When the attack a hit reaction interrupted had started. A sheet with no hurt clip goes on with it.
/// </param>
public readonly record struct CharacterAnimationCue(
    CharacterAnimation Animation,
    ulong StartTick,
    ulong? AttackStartTick = null
)
{
    /// <summary>The animation the player started by name, shown while standing.</summary>
    public string? Emote { get; init; }

    /// <summary>When <see cref="Emote"/> started on the shared animation clock.</summary>
    public ulong EmoteStartTick { get; init; }

    /// <summary>Whether the entity walked since the cue, which ends an animation that stays.</summary>
    public bool Moved { get; init; }
}

/// <summary>What an entity is playing.</summary>
/// <param name="Clip">The animation of the sheet.</param>
/// <param name="Elapsed">The ticks since it started.</param>
/// <param name="Walking">Whether its pictures follow the distance walked instead of the clock.</param>
public readonly record struct PlayingAnimation(SpriteSheetAnimation Clip, ulong Elapsed, bool Walking);
