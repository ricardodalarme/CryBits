using CryBits.Content.Localization;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Content.Definitions;

/// <summary>A task with objectives and a reward.</summary>
/// <remarks>Accepting and handing in happen in a <see cref="DialogueDefinition"/>.</remarks>
[FormType(TextKey = "quest",
    NameHelp = "The quest name players read in their quest log.",
    DescriptionHelp = "A short sentence that explains the goal of the quest.",
    Groups = ["General", "Requirements", "Objectives", "Rewards"])]
[Definition("quest", List = "quests", Title = "Quests")]
public sealed record QuestDefinition : Definition<QuestDefinition>
{
    /// <summary>The most objectives one quest can have.</summary>
    public const int MaxObjectives = 4;

    private readonly ImmutableArray<QuestObjective> _objectives = [];
    private readonly ImmutableArray<ItemStackDefinition> _rewards = [];
    private readonly ImmutableArray<Condition> _startConditions = [];
    private readonly ImmutableArray<Condition> _completeConditions = [];

    /// <summary>The lowest level that may accept the quest.</summary>
    /// <summary>Whether, and when, a finished quest is offered again.</summary>
    [Form("Can be done again", "Never, as soon as it is handed in, or once a day (the day turns at midnight UTC).", Group = "Requirements")]
    public QuestRepeat Repeat { get; init; }

    [Form("Minimum level", "The lowest level that may accept the quest.", Group = "Requirements", Min = 0)]
    public int MinLevel { get; init; }

    /// <summary>A quest that must be handed in first.</summary>
    [Form("Requires quest", "A quest that must be handed in before this one can be accepted.", Group = "Requirements")]
    public ContentId<QuestDefinition>? Requires { get; init; }

    /// <summary>Everything that must be met before the quest can be handed in.</summary>
    [Form("Objectives", "Everything that must be met before the quest can be handed in.", Group = "Objectives")]
    public ImmutableArray<QuestObjective> Objectives
    {
        get => _objectives;
        init => _objectives = ContentArrays.Normalize(value);
    }

    /// <summary>The experience paid on hand-in.</summary>
    [Form("Experience", "The experience paid when the quest is handed in.", Group = "Rewards", Min = 0)]
    public int Experience { get; init; }

    /// <summary>The items paid on hand-in.</summary>
    [Form("Rewards", "The items paid when the quest is handed in.", Group = "Rewards")]
    public ImmutableArray<ItemStackDefinition> Rewards
    {
        get => _rewards;
        init => _rewards = ContentArrays.Normalize(value);
    }

    /// <summary>Shared conditions that must hold for a character to accept this quest.</summary>
    [Form("Can be started only when", "Every condition must hold to accept this quest.", Group = "Requirements")]
    public ImmutableArray<Condition> StartConditions
    {
        get => _startConditions;
        init => _startConditions = ContentArrays.Normalize(value);
    }

    /// <summary>Shared conditions that must hold for a character to hand in this quest.</summary>
    [Form("Can be handed in only when", "Every condition must hold to finish and hand in this quest.", Group = "Requirements")]
    public ImmutableArray<Condition> CompleteConditions
    {
        get => _completeConditions;
        init => _completeConditions = ContentArrays.Normalize(value);
    }
}

/// <summary>When a finished quest can be taken again.</summary>
public enum QuestRepeat
{
    /// <summary>Done once.</summary>
    Never = 0,

    /// <summary>Offered again as soon as it is handed in.</summary>
    Always = 1,

    /// <summary>Offered again the next day.</summary>
    Daily = 2,
}

/// <summary>
/// One goal of a quest. Exactly one of <paramref name="Kill"/>, <paramref name="Item"/>,
/// <paramref name="Talk"/>, <paramref name="Reach"/> and <paramref name="Variable"/> says what kind it is.
/// </summary>
/// <param name="Kill">The kind of NPC to defeat.</param>
/// <param name="Item">The item to bring; it is taken when the quest is handed in.</param>
/// <param name="Count">How many, or the number the variable must reach.</param>
/// <param name="Talk">The NPC to talk to.</param>
/// <param name="Reach">The map to arrive at.</param>
/// <param name="Variable">A variable of the player that must reach <paramref name="Count"/>.</param>
/// <param name="Label">The words shown for the goal instead of the generated ones.</param>
public readonly record struct QuestObjective(
    [property: Form("Defeat NPC")]
    ContentId<NpcDefinition>? Kill,
    [property: Form("Bring item")]
    ContentId<ItemDefinition>? Item,
    [property: Form("Count", Min = 1, Start = 1)]
    int Count,
    [property: Form("Talk to NPC")]
    ContentId<NpcDefinition>? Talk = null,
    [property: Form("Go to map")]
    MapId? Reach = null,
    [property: Form("Or a variable reaches the count")]
    string? Variable = null,
    [property: Form("Goal text (optional)")]
    LocalizationKey Label = default);
