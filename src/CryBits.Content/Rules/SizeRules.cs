namespace CryBits.Content.Rules;

/// <summary>How much a character carries: the size of the bag, the hotbar and the quest log.</summary>
public sealed record SizeRules
{
    /// <summary>The largest bag a game can choose.</summary>
    public const int MaxBagSlots = 64;

    /// <summary>The largest hotbar a game can choose. The first ten slots have number keys.</summary>
    public const int MaxHotbarSlots = 10;

    /// <summary>The largest quest log a game can choose, finished quests included.</summary>
    public const int MaxQuestSlots = 128;

    /// <summary>A bag of 30, a hotbar of 10 and 128 quests.</summary>
    public static SizeRules Default { get; } = new();

    /// <summary>The item slots of a bag.</summary>
    public int BagSlots { get; init; } = 30;

    /// <summary>The slots of the hotbar.</summary>
    public int HotbarSlots { get; init; } = 10;

    /// <summary>The quests a character can have accepted, finished ones included.</summary>
    public int QuestSlots { get; init; } = MaxQuestSlots;

    /// <summary>Whether every value is in range.</summary>
    public bool IsValid =>
        BagSlots is >= 1 and <= MaxBagSlots
        && HotbarSlots is >= 1 and <= MaxHotbarSlots
        && QuestSlots is >= 1 and <= MaxQuestSlots;
}
