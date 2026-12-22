using System.Globalization;
using CryBits.Client.Runtime.Events;
using CryBits.Core.Ids;
using CryBits.Rendering.DrawLists;

namespace CryBits.Client.Host.World;

/// <summary>Turns what happened into floating text over the world.</summary>
public static class Feedback
{
    /// <summary>Shows one event.</summary>
    /// <param name="labels">Where the text floats.</param>
    /// <param name="raised">What happened.</param>
    /// <param name="self">The player's character.</param>
    public static void Show(WorldLabels labels, in ClientEvent raised, EntityKey self)
    {
        ArgumentNullException.ThrowIfNull(labels);

        string Number(int amount) => amount.ToString(CultureInfo.InvariantCulture);
        switch (raised.Kind)
        {
            case ClientEventKind.Damage:
                var critical = raised.Detail != 0;
                labels.Float(
                    raised.Target,
                    critical ? Number(raised.Amount) + "!" : Number(raised.Amount),
                    raised.Target == self ? new Rgba(255, 90, 90, 255)
                    : critical ? new Rgba(255, 200, 60, 255)
                    : new Rgba(255, 255, 255, 255));
                break;
            case ClientEventKind.Experience when raised.Subject == self:
                labels.Float(self, "+" + Number(raised.Amount) + " XP", new Rgba(190, 140, 255, 255));
                break;
            case ClientEventKind.LevelUp:
                labels.Float(raised.Subject, "Level up!", new Rgba(255, 220, 90, 255));
                break;
        }
    }
}
