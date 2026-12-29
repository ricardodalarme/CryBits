using System.Globalization;
using CryBits.Client.Combat;
using CryBits.Client.Events;
using CryBits.Client.Progression;
using CryBits.Content.Definitions.Combat;
using CryBits.Core.Ids;
using CryBits.Rendering.DrawLists;

namespace CryBits.Client.World;

/// <summary>Turns what happened into floating text over the world.</summary>
public static class Feedback
{
    /// <summary>Shows one event.</summary>
    /// <param name="labels">Where the text floats.</param>
    /// <param name="raised">What happened.</param>
    /// <param name="self">The player's character.</param>
    /// <param name="words">Looks up a localized word by key with an English fallback.</param>
    /// <param name="hideNumber">Whether an ordinary hit is too small to be worth a number.</param>
    public static void Show(
        WorldLabels labels,
        in ClientEvent raised,
        EntityKey self,
        Func<string, string, string>? words = null,
        bool hideNumber = false
    )
    {
        ArgumentNullException.ThrowIfNull(labels);

        string Number(int amount) => amount.ToString(CultureInfo.InvariantCulture);
        switch (raised)
        {
            case DamageRaised damage:
                var outcome = damage.Outcome;
                if (hideNumber && outcome == HitOutcome.Normal)
                {
                    break;
                }

                string Word(string key, string fallback) => words?.Invoke(key, fallback) ?? fallback;

                // Words and signs carry the meaning; colour only repeats it.
                var (text, color) = outcome switch
                {
                    HitOutcome.Miss => (Word("ui.float.miss", "Miss"), new Rgba(190, 190, 190, 255)),
                    HitOutcome.Dodge => (Word("ui.float.dodge", "Dodge"), new Rgba(190, 190, 190, 255)),
                    HitOutcome.Immune => (Word("ui.float.immune", "Immune"), new Rgba(190, 190, 190, 255)),
                    HitOutcome.Absorbed => (
                        Word("ui.float.shield", "Shield") + " " + Number(damage.ShieldAbsorbed),
                        new Rgba(120, 190, 255, 255)
                    ),
                    HitOutcome.Heal => ("+" + Number(damage.DamageAmount), new Rgba(110, 230, 110, 255)),
                    HitOutcome.Block => (
                        Word("ui.float.block", "Block") + " " + Number(damage.DamageAmount),
                        new Rgba(160, 200, 235, 255)
                    ),
                    HitOutcome.Critical => (Number(damage.DamageAmount) + "!", new Rgba(255, 200, 60, 255)),
                    _ => (Number(damage.DamageAmount), new Rgba(255, 255, 255, 255)),
                };
                labels.Float(
                    damage.Target,
                    text,
                    damage.Target == self && outcome is HitOutcome.Normal or HitOutcome.Critical
                        ? new Rgba(255, 90, 90, 255)
                        : color
                );
                break;
            case ExperienceRaised experience when experience.Subject == self:
                labels.Float(self, "+" + Number(experience.Amount) + " XP", new Rgba(190, 140, 255, 255));
                break;
            case LevelUpRaised:
                labels.Float(raised.Subject, "Level up!", new Rgba(255, 220, 90, 255));
                break;
        }
    }
}
