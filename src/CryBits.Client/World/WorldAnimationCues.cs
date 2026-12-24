using CryBits.Client.Events;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Rendering.Animation;
using CryBits.Rendering.Views;

namespace CryBits.Client.World;

/// <summary>
/// Maps replicated client events to the transient one-shot character animations WorldView draws.
/// </summary>
/// <remarks>
/// <para>
/// Damage starts an attack on the attacker and a hurt reaction on the victim, a death event starts the
/// death clip, and a despawn drops the entity's cue. A replica reset clears every cue because the live
/// set was replaced by a keyframe.
/// </para>
/// <para>
/// Cast has no replicated fact yet, so no client event records a cast cue; callers may still pass one
/// to the animation selector directly.
/// </para>
/// </remarks>
public sealed class WorldAnimationCues
{
    private readonly Dictionary<EntityKey, CharacterAnimationCue> _cues = [];
    private readonly HashSet<EntityKey> _dead = [];

    /// <summary>Records the cue a replicated client event starts at the animation clock tick.</summary>
    /// <param name="raised">The event to interpret.</param>
    /// <param name="tick">The shared animation clock tick when the event was observed.</param>
    public void Record(in ClientEvent raised, ulong tick)
    {
        switch (raised.Kind)
        {
            case ClientEventKind.Damage:
                if ((HitOutcome)raised.Detail != HitOutcome.Heal)
                {
                    _cues[raised.Subject] = new CharacterAnimationCue(CharacterAnimation.Attack, tick);
                }

                if ((HitOutcome)raised.Detail is not (HitOutcome.Miss or HitOutcome.Dodge
                    or HitOutcome.Immune or HitOutcome.Absorbed or HitOutcome.Heal))
                {
                    _cues[raised.Target] = new CharacterAnimationCue(
                        CharacterAnimation.Hurt, tick, AttackUnder(raised.Target));
                }

                break;
            case ClientEventKind.EntityDied:
                _cues[raised.Subject] = new CharacterAnimationCue(CharacterAnimation.Death, tick);
                break;
            case ClientEventKind.EntityDespawned:
                _dead.Remove(raised.Subject);
                _cues.Remove(raised.Subject);
                break;
            case ClientEventKind.ReplicaReset:
                _cues.Clear();
                _dead.Clear();
                break;
        }
    }

    // The attack a hit reaction is about to cover, for sheets that do not draw being hit.
    private ulong? AttackUnder(EntityKey entity) =>
        !_cues.TryGetValue(entity, out CharacterAnimationCue cue) ? null
        : cue.Animation == CharacterAnimation.Attack ? cue.StartTick
        : cue.AttackStartTick;

    /// <summary>
    /// Follows an entity's health, so a death clip still running when it comes back to life stops.
    /// </summary>
    /// <remarks>
    /// Only a change from dead to alive drops the cue: the death event may arrive before the snapshot that
    /// shows the empty health pool.
    /// </remarks>
    /// <param name="entity">The durable entity identity.</param>
    /// <param name="dead">Whether the replica currently shows the entity without health.</param>
    public void Observe(EntityKey entity, bool dead)
    {
        if (dead)
        {
            _dead.Add(entity);
        }
        else if (_dead.Remove(entity)
            && _cues.TryGetValue(entity, out CharacterAnimationCue cue)
            && cue.Animation == CharacterAnimation.Death)
        {
            _cues.Remove(entity);
        }
    }

    /// <summary>Gets the cue recorded for an entity.</summary>
    /// <param name="entity">The durable entity identity.</param>
    /// <returns>The recorded cue, or <see langword="null"/> when the entity has none.</returns>
    public CharacterAnimationCue? CueFor(EntityKey entity) =>
        _cues.TryGetValue(entity, out CharacterAnimationCue cue) ? cue : null;

    /// <summary>Gets the cue recorded for an entity.</summary>
    /// <param name="entity">The replica entity to look up by its durable identity.</param>
    /// <returns>The recorded cue, or <see langword="null"/> when the entity has none.</returns>
    public CharacterAnimationCue? CueFor(ReplicaEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return CueFor(entity.Key);
    }
}
