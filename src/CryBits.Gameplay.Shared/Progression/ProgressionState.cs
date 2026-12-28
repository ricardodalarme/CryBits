using System.Text.Json.Nodes;
using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Components;

namespace CryBits.Gameplay.Shared.Progression;

/// <summary>
/// The experience, level, and allocated attributes of an entity.
/// </summary>
/// <remarks>
/// Attributes are stored as allocated points instead of derived values, so a content change re-derives
/// stats deterministically. A default value is a level-zero entity with no experience and no points,
/// which no system can mistake for a leveled character.
/// </remarks>
/// <param name="Experience">The accumulated experience points.</param>
/// <param name="Level">The current level.</param>
/// <param name="StatPoints">The unspent attribute points.</param>
/// <param name="Strength">The points allocated to strength.</param>
/// <param name="Endurance">The points allocated to endurance.</param>
/// <param name="Intelligence">The points allocated to intelligence.</param>
/// <param name="Agility">The points allocated to agility.</param>
/// <param name="Will">The points allocated to will.</param>
/// <param name="CustomStats">
/// The allocated points of every content-defined stat, by catalog index; all zero when the game defines
/// none or the character has spent nothing on them.
/// </param>
// Content-defined stats are held by catalog position and saved by stat key, so a content change that moves a
// stat does not move the points spent on it.
[Component("rpg.progression", Saved = true, Version = 1, SeenBy = Audience.Owner)]
public readonly record struct ProgressionState(
    long Experience,
    int Level,
    int StatPoints,
    int Strength,
    int Endurance,
    int Intelligence,
    int Agility,
    int Will,
    StatValues CustomStats = default
) : ISavedForm<ProgressionState>
{
    /// <inheritdoc />
    public static string Save(in ProgressionState value, in SaveScope scope)
    {
        var stats = new JsonObject();
        var defined = scope.Content.Definitions.Stats.All;
        for (var index = 0; index < defined.Length && index < StatValues.Capacity; index++)
        {
            stats[defined[index].Key] = value.CustomStats.Get(index);
        }

        return new JsonObject
        {
            ["experience"] = value.Experience,
            ["level"] = value.Level,
            ["statPoints"] = value.StatPoints,
            ["strength"] = value.Strength,
            ["endurance"] = value.Endurance,
            ["intelligence"] = value.Intelligence,
            ["agility"] = value.Agility,
            ["will"] = value.Will,
            ["stats"] = stats,
        }.ToJsonString();
    }

    /// <inheritdoc />
    public static ProgressionState Load(string data, ProgressionState current, in SaveScope scope)
    {
        var saved = SavedJson.Object(data);
        var level = SavedJson.Number<int>(saved, "level");
        var experience = SavedJson.Number<long>(saved, "experience");
        var points = SavedJson.Number<int>(saved, "statPoints");
        if (level < 1 || experience < 0 || points < 0)
        {
            throw new ArgumentException("A saved level starts at 1 and experience and points are not negative.");
        }

        var custom = current.CustomStats;
        var stats = SavedJson.Child(saved, "stats");
        var defined = scope.Content.Definitions.Stats.All;
        for (var index = 0; index < defined.Length && index < StatValues.Capacity; index++)
        {
            if (stats.ContainsKey(defined[index].Key))
            {
                custom = custom.With(index, SavedJson.Number<int>(stats, defined[index].Key));
            }
        }

        foreach (var (key, _) in stats)
        {
            var known = false;
            foreach (var stat in defined)
            {
                known |= string.Equals(stat.Key, key, StringComparison.Ordinal);
            }

            if (!known)
            {
                scope.Missing?.Invoke("stat", key);
            }
        }

        return new ProgressionState(
            experience,
            level,
            points,
            SavedJson.Number<int>(saved, "strength"),
            SavedJson.Number<int>(saved, "endurance"),
            SavedJson.Number<int>(saved, "intelligence"),
            SavedJson.Number<int>(saved, "agility"),
            SavedJson.Number<int>(saved, "will"),
            custom
        );
    }
}
