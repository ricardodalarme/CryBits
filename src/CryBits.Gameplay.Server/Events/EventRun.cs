using System.Globalization;

namespace CryBits.Gameplay.Server.Events;

/// <summary>
/// Where a player is in an event. It is kept as a character variable, so it is saved in the same snapshot
/// as the items and switches it changed and a restart or a lost connection can neither repeat nor lose a
/// reward.
/// </summary>
/// <param name="Event">The event.</param>
/// <param name="Placement">The copy it was started from.</param>
/// <param name="Page">The page that runs.</param>
/// <param name="Step">The next step.</param>
/// <param name="Applied">Whether it has already changed something.</param>
/// <param name="State">
/// A small text a waiting command left for itself, or empty. It is saved with the run so a command of a
/// game goes on after a reconnect.
/// </param>
internal readonly record struct EventRun(
    Guid Event,
    Guid Placement,
    int Page,
    int Step,
    bool Applied,
    string State = ""
)
{
    /// <summary>The variable that holds the running event.</summary>
    internal const string Key = "rpg.event";

    /// <summary>The most characters a waiting command may keep between ticks.</summary>
    internal const int MaxStateLength = 96;

    /// <summary>The variable that holds a copy a refusal stopped halfway.</summary>
    internal static string ParkedKey(Guid placement) => $"e.{placement:N}.parked";

    internal string Write()
    {
        var state = State ?? string.Empty;
        if (state.Length > MaxStateLength)
        {
            state = state[..MaxStateLength];
        }

        var head = string.Create(
            CultureInfo.InvariantCulture,
            $"{Event:N}:{Placement:N}:{Page}:{Step}:{(Applied ? 1 : 0)}"
        );
        // An empty state keeps the five-field form older saves use.
        return state.Length == 0 ? head : $"{head}:{state}";
    }

    internal static bool TryRead(string? text, out EventRun run)
    {
        run = default;
        var parts = (text ?? string.Empty).Split(':', 6);
        if (
            parts.Length is not (5 or 6)
            || !Guid.TryParse(parts[0], out var definition)
            || !Guid.TryParse(parts[1], out var placement)
            || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var page)
            || !int.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out var step)
        )
        {
            return false;
        }

        var state = parts.Length == 6 ? parts[5] : string.Empty;
        if (state.Length > MaxStateLength)
        {
            state = state[..MaxStateLength];
        }

        run = new EventRun(definition, placement, page, step, parts[4] == "1", state);
        return true;
    }
}
