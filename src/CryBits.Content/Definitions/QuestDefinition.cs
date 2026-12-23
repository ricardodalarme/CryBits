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

/// <summary>
/// One goal of a quest: defeat an NPC a number of times, or bring a number of items. Exactly one of
/// <paramref name="Kill"/> and <paramref name="Item"/> is set.
/// </summary>
/// <param name="Kill">The NPC to defeat.</param>
/// <param name="Item">The item to bring. It is taken on hand-in.</param>
/// <param name="Count">How many.</param>
public readonly record struct QuestObjective(
    ContentId<NpcDefinition>? Kill,
    ContentId<ItemDefinition>? Item,
    int Count);
