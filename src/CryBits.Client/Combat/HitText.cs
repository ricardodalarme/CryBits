using System.Globalization;
using CryBits.Client.Events;
using CryBits.Client.Screens;
using CryBits.Content.Definitions;

namespace CryBits.Client.Combat;

/// <summary>One sentence about a hit, naming both sides and the reason for the number.</summary>
public static class HitText
{
    /// <summary>The sentence.</summary>
    /// <param name="context">The names and texts.</param>
    /// <param name="damage">A damage event.</param>
    public static string Of(ScreenContext context, in DamageRaised damage)
    {
        var self = context.Player.Key;
        var texts = context.Texts;
        var attacker = damage.Subject == self ? texts.Local("ui.combat.you", "You") : context.Names.Of(damage.Subject);
        var target =
            damage.Target == self ? texts.Local("ui.combat.you_target", "you") : context.Names.Of(damage.Target);
        var amount = damage.DamageAmount.ToString(CultureInfo.CurrentCulture);
        var line = damage.Outcome switch
        {
            HitOutcome.Critical => texts.Format(
                "ui.combat.critical",
                "{0} > {1}: {2} (critical)",
                attacker,
                target,
                amount
            ),
            HitOutcome.Miss => texts.Format("ui.combat.miss", "{0} > {1}: missed", attacker, target),
            HitOutcome.Dodge => texts.Format("ui.combat.dodge", "{0} > {1}: dodged", attacker, target),
            HitOutcome.Block => texts.Format(
                "ui.combat.block",
                "{0} > {1}: {2} (blocked part)",
                attacker,
                target,
                amount
            ),
            HitOutcome.Immune => texts.Format("ui.combat.immune", "{0} > {1}: immune", attacker, target),
            HitOutcome.Absorbed => texts.Format(
                "ui.combat.absorbed",
                "{0} > {1}: stopped by a shield ({2})",
                attacker,
                target,
                damage.ShieldAbsorbed
            ),
            HitOutcome.Heal => texts.Format("ui.combat.heal", "{0} > {1}: healed {2}", attacker, target, amount),
            _ => texts.Format("ui.combat.hit", "{0} > {1}: {2}", attacker, target, amount),
        };
        return damage.ShieldAbsorbed > 0 && damage.Outcome != HitOutcome.Absorbed
            ? line + " " + texts.Format("ui.combat.shield", "(shield took {0})", damage.ShieldAbsorbed)
            : line;
    }
}
