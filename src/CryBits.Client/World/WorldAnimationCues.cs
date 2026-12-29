using CryBits.Client.Combat;
using CryBits.Client.Events;
using CryBits.Client.Replication;
using CryBits.Client.Spells;
using CryBits.Content.Definitions.Combat;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Rendering.Animation;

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
        switch (raised)
        {
            case DamageRaised damage:
                Swing(damage, tick);
                Flinch(damage, tick);
                break;
            case SwungRaised:
                _cues[raised.Subject] = new CharacterAnimationCue(CharacterAnimation.Attack, tick);
                break;
            case EntityDiedRaised:
                _cues[raised.Subject] = new CharacterAnimationCue(CharacterAnimation.Death, tick);
                break;
            case EntityDespawnedRaised:
                _dead.Remove(raised.Subject);
                _cues.Remove(raised.Subject);
                break;
            case ReplicaResetRaised:
                _cues.Clear();
                _dead.Clear();
                break;
            case SpellRaised spell:
                if (spell.Kind == SpellEventKind.Cast)
                {
                    _cues[spell.Subject] = new CharacterAnimationCue(CharacterAnimation.Cast, tick);
                }

                break;
        }
    }

    /// <summary>Starts the attacker's part of a hit.</summary>
    /// <param name="raised">The damage.</param>
    /// <param name="tick">The shared animation clock tick.</param>
    public void Swing(in DamageRaised raised, ulong tick)
    {
        // A spell's own damage must not replace the cast pose, and a hit does not restart an attack
        // whose wind-up already started it.
        if (
            raised.Outcome != HitOutcome.Heal
            && raised.Source != DamageSource.Effect
            && !(_cues.TryGetValue(raised.Subject, out var cue) && cue.Animation == CharacterAnimation.Attack)
        )
        {
            _cues[raised.Subject] = new CharacterAnimationCue(CharacterAnimation.Attack, tick);
        }
    }

    /// <summary>Starts the victim's part of a hit, when the blow lands.</summary>
    /// <param name="raised">The damage.</param>
    /// <param name="tick">The shared animation clock tick.</param>
    public void Flinch(in DamageRaised raised, ulong tick)
    {
        if (
            raised.Outcome
                is not (
                    HitOutcome.Miss
                    or HitOutcome.Dodge
                    or HitOutcome.Immune
                    or HitOutcome.Absorbed
                    or HitOutcome.Heal
                )
            && !_dead.Contains(raised.Target)
        )
        {
            _cues[raised.Target] = new CharacterAnimationCue(CharacterAnimation.Hurt, tick, AttackUnder(raised.Target));
        }
    }

    // The attack a hit reaction is about to cover, for sheets that do not draw being hit.
    private ulong? AttackUnder(EntityKey entity) =>
        !_cues.TryGetValue(entity, out var cue) ? null
        : cue.Animation == CharacterAnimation.Attack ? cue.StartTick
        : cue.AttackStartTick;

    /// <summary>Keeps a character in the pose it is in while the animation clock moves on.</summary>
    /// <param name="entity">The durable entity identity.</param>
    /// <param name="ticks">How far the clock moved.</param>
    public void Hold(EntityKey entity, ulong ticks)
    {
        if (_cues.TryGetValue(entity, out var cue))
        {
            _cues[entity] = cue with
            {
                StartTick = cue.StartTick + ticks,
                AttackStartTick = cue.AttackStartTick + ticks,
            };
        }
    }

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
        else if (
            _dead.Remove(entity)
            && _cues.TryGetValue(entity, out var cue)
            && cue.Animation == CharacterAnimation.Death
        )
        {
            _cues.Remove(entity);
        }
    }

    /// <summary>Follows whether an entity walks.</summary>
    /// <param name="entity">The durable entity identity.</param>
    /// <param name="moving">Whether the replica shows it walking.</param>
    public void Follow(EntityKey entity, bool moving)
    {
        if (moving && _cues.TryGetValue(entity, out var cue) && !cue.Moved)
        {
            _cues[entity] = cue with { Moved = true };
        }
    }

    /// <summary>Gets the cue recorded for an entity.</summary>
    /// <param name="entity">The durable entity identity.</param>
    /// <returns>The recorded cue, or <see langword="null"/> when the entity has none.</returns>
    public CharacterAnimationCue? CueFor(EntityKey entity)
    {
        return _cues.TryGetValue(entity, out var found) ? found : null;
    }

    /// <summary>Gets the cue recorded for an entity.</summary>
    /// <param name="entity">The replica entity to look up by its durable identity.</param>
    /// <returns>The recorded cue, or <see langword="null"/> when the entity has none.</returns>
    public CharacterAnimationCue? CueFor(ReplicaEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return CueFor(entity.Key);
    }
}
