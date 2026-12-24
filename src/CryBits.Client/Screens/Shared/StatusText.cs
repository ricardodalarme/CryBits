using CryBits.Core.Ids;
using CryBits.Rendering.Views;
using System.Globalization;
using System.Text;

namespace CryBits.Client.Screens.Shared;

/// <summary>How long a status lasts and the short form lists show beside a name.</summary>
public static class StatusText
{
    private const long TicksPerSecond = 20;

    /// <summary>The whole seconds left, at least one while the status is on, or zero for one without an end.</summary>
    public static int RemainingSeconds(long expiresAtTick, long currentTick)
    {
        if (expiresAtTick <= 0)
        {
            return 0;
        }

        var remaining = expiresAtTick - currentTick;
        if (remaining <= 0)
        {
            return 1;
        }

        return (int)((remaining + TicksPerSecond - 1) / TicksPerSecond);
    }

    /// <summary>The statuses of one character as a bracketed list, or empty.</summary>
    /// <param name="context">The world and texts.</param>
    /// <param name="key">Who.</param>
    public static string Summary(ScreenContext context, EntityKey key)
    {
        if (!context.World.TryGet(key, out var entity) || entity.ActiveStatuses.IsEmpty)
        {
            return string.Empty;
        }

        var currentTick = (long)context.World.LastServerTick;
        var sb = new StringBuilder();
        var count = 0;
        foreach (var entry in entity.ActiveStatuses.Entries)
        {
            if (!context.Content.Definitions.Statuses.TryGet(entry.StatusId, out var def))
            {
                continue;
            }

            if (count > 0)
            {
                sb.Append(", ");
            }

            sb.Append(context.Texts.Text(def.Name));
            if (entry.Stacks > 1)
            {
                sb.Append('x');
                sb.Append(entry.Stacks.ToString(CultureInfo.InvariantCulture));
            }

            var seconds = RemainingSeconds(entry.ExpiresAtTick, currentTick);
            if (seconds > 0)
            {
                sb.Append(' ');
                sb.Append(seconds.ToString(CultureInfo.InvariantCulture));
                sb.Append('s');
            }

            count++;
            if (count >= 4)
            {
                break;
            }
        }

        return count > 0 ? $"  [{sb}]" : string.Empty;
    }
}
