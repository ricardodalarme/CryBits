using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Persistence.Models;

/// <summary>
/// One accepted quest of a durable character, with the progress of each objective.
/// </summary>
/// <remarks>
/// Slots are stored sparsely: only accepted or finished quests appear, each at a distinct slot inside
/// <c>0..<see cref="Capacity"/>)</c>. A quest identity is preserved even when the loaded content does
/// not define it, so a character keeps its log across content edits; an empty identity is a hole and
/// is dropped when the document is normalized.
/// </remarks>
/// <param name="Slot">The zero-based quest slot index.</param>
/// <param name="Quest">The accepted quest identity.</param>
/// <param name="Kills0">Defeats counted for the first objective.</param>
/// <param name="Kills1">Defeats counted for the second objective.</param>
/// <param name="Kills2">Defeats counted for the third objective.</param>
/// <param name="Kills3">Defeats counted for the fourth objective.</param>
/// <param name="Done">Whether the quest was handed in.</param>
public readonly record struct QuestSlotState(
    int Slot,
    ContentId<QuestDefinition> Quest,
    int Kills0,
    int Kills1,
    int Kills2,
    int Kills3,
    bool Done)
{
    /// <summary>The number of quest slots a character has.</summary>
    public const int Capacity = 128;

    /// <summary>The number of objectives one quest can track.</summary>
    public const int MaxObjectives = 4;

    /// <summary>Returns <see langword="true"/> when the slot and progress values are consistent.</summary>
    public bool IsValid =>
        Slot >= 0
        && Slot < Capacity
        && Kills0 >= 0
        && Kills1 >= 0
        && Kills2 >= 0
        && Kills3 >= 0;

    /// <summary>Gets the defeats counted for one objective.</summary>
    /// <param name="objective">The objective index, from zero to three.</param>
    /// <returns>The number of defeats counted.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="objective"/> is not a valid objective index (0 through 3).
    /// </exception>
    public int Kills(int objective)
    {
        if ((uint)objective >= MaxObjectives)
        {
            throw new ArgumentOutOfRangeException(
                nameof(objective),
                objective,
                $"A quest objective index must be smaller than {MaxObjectives}.");
        }

        return objective switch
        {
            0 => Kills0,
            1 => Kills1,
            2 => Kills2,
            _ => Kills3,
        };
    }
}
