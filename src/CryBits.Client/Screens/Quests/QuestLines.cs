using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Client.Screens.Quests;

/// <summary>One objective of an accepted quest with its current progress.</summary>
/// <param name="Text">The localized target and the current and needed counts.</param>
/// <param name="Current">The current count.</param>
/// <param name="Count">The count the objective needs.</param>
/// <param name="Met">Whether the objective is complete.</param>
public sealed record QuestObjectiveLine(string Text, int Current, int Count, bool Met);

/// <summary>One accepted quest with its localized text, objectives and rewards.</summary>
/// <param name="Quest">The quest definition identity.</param>
/// <param name="Name">The localized quest name.</param>
/// <param name="Description">The localized quest description, or empty.</param>
/// <param name="Done">Whether the quest was handed in.</param>
/// <param name="Ready">Whether every objective is met and the quest can be handed in.</param>
/// <param name="Objectives">The objective lines in definition order.</param>
/// <param name="Rewards">The localized reward summary.</param>
public sealed record QuestLine(
    ContentId<QuestDefinition> Quest,
    string Name,
    string Description,
    bool Done,
    bool Ready,
    IReadOnlyList<QuestObjectiveLine> Objectives,
    string Rewards);
