using CryBits.Client.Events;
using CryBits.Client.Screens;
using CryBits.Content.Definitions;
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

    /// <inheritdoc />
    public override void OnEvent(in ClientEvent raised)
    {
        var self = Context.Player.Key;
        switch (raised)
        {
            // Healing starts no fight and picks no target.
            case DamageRaised
                when (HitOutcome)raised.Detail != HitOutcome.Heal && raised.Subject == self && raised.Target != self:
                Record(raised.Target);
                break;
            case DamageRaised when (HitOutcome)raised.Detail != HitOutcome.Heal && raised.Target == self:
                Record(raised.Subject);
                break;
            case ReplicaResetRaised:
            case EntityDiedRaised when raised.Subject == self:
                Clear();
                break;
        }
    }
}
