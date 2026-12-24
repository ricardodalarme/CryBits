using CryBits.Content.Localization;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Content.Definitions;

/// <summary>A task with objectives and a reward.</summary>
/// <remarks>Accepting and handing in happen in a <see cref="DialogueDefinition"/>.</remarks>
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
    public QuestRepeat Repeat { get; init; }

    public int MinLevel { get; init; }

    /// <summary>A quest that must be handed in first.</summary>
    public ContentId<QuestDefinition>? Requires { get; init; }

    /// <summary>Everything that must be met before the quest can be handed in.</summary>
    public ImmutableArray<QuestObjective> Objectives
    {
        get => _objectives;
        init => _objectives = ContentArrays.Normalize(value);
    }

    /// <summary>The experience paid on hand-in.</summary>
    public int Experience { get; init; }

    /// <summary>The items paid on hand-in.</summary>
    public ImmutableArray<ItemStackDefinition> Rewards
    {
        get => _rewards;
        init => _rewards = ContentArrays.Normalize(value);
    }

    /// <summary>Shared conditions that must hold for a character to accept this quest.</summary>
    public ImmutableArray<Condition> StartConditions
    {
        get => _startConditions;
        init => _startConditions = ContentArrays.Normalize(value);
    }

    /// <summary>Shared conditions that must hold for a character to hand in this quest.</summary>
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
    ContentId<NpcDefinition>? Kill,
    ContentId<ItemDefinition>? Item,
    int Count,
    ContentId<NpcDefinition>? Talk = null,
    MapId? Reach = null,
    string? Variable = null,
    LocalizationKey Label = default);
