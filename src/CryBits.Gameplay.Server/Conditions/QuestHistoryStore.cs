using CryBits.Gameplay.Server.Services;

namespace CryBits.Gameplay.Server.Conditions;

/// <summary>Per-character saved store for completed and repeatable quest history.</summary>
public sealed class QuestHistoryStore() : CharacterSectionStore(SectionNameValue)
{
    /// <summary>The save section name for quest history.</summary>
    public const string SectionNameValue = "rpg.quest_history";
}
