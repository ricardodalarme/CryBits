using CryBits.Client.Events;
using CryBits.Client.Screens;
using CryBits.Content.Definitions.Combat;
using CryBits.Core.Ids;

namespace CryBits.Client.Combat;

/// <summary>Whether the local player recently gave or took a hit and is still in combat.</summary>
public sealed class CombatState(ScreenContext context) : ScreenPart(context)
{
    private long _untilMs;

    /// <summary>Whether the player is still in combat.</summary>
    public bool InCombat => SecondsLeft > 0;

    /// <summary>The whole seconds left until the player leaves combat, or zero out of combat.</summary>
    public int SecondsLeft
    {
        get
        {
            var remainingMs = _untilMs - Environment.TickCount64;
            return remainingMs > 0 ? (int)((remainingMs + 999) / 1000) : 0;
        }
    }

    /// <summary>Marks the player as in combat for the game's configured combat duration.</summary>
    /// <param name="other">Who was fought.</param>
    public void Record(EntityKey other)
    {
        var rules = Context.Content.Rules.FairPlay;
        var seconds =
            Context.World.TryGet(other, out var entity) && entity.Profile is not null
                ? rules.PlayerCombatSeconds
                : rules.CombatSeconds;
        if (seconds <= 0)
        {
            return;
        }

        _untilMs = Math.Max(_untilMs, Environment.TickCount64 + (seconds * 1000L));
        Context.Changed();
    }

    private void Clear()
    {
        if (_untilMs == 0)
        {
            return;
        }

        _untilMs = 0;
        Context.Changed();
    }

    internal void Read(DamageRaised damage)
    {
        var self = Context.Player.Key;
        if (damage.Outcome == HitOutcome.Heal)
        {
            return;
        }

        if (damage.Subject == self && damage.Target != self)
        {
            Record(damage.Target);
        }
        else if (damage.Target == self)
        {
            Record(damage.Subject);
        }
    }

    internal void ResetFromReplica() => Clear();

    internal void EntityDied(EntityDiedRaised died)
    {
        if (died.Subject == Context.Player.Key)
        {
            Clear();
        }
    }
}
