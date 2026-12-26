using CryBits.Content.Localization;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Content.Definitions;

/// <summary>A conversation an NPC holds with one player.</summary>
/// <remarks>
/// The conversation starts at the first node whose <see cref="DialogueNode.When"/> holds, so greetings that
/// depend on a quest go before the plain one. A choice then jumps to a node by its key.
/// </remarks>
[Definition("dialogue", List = "dialogues", Title = "Dialogues")]
public sealed record DialogueDefinition : Definition<DialogueDefinition>
{
    /// <summary>The most choices one node can offer.</summary>
    public const int MaxChoices = 8;

    private readonly ImmutableArray<DialogueNode> _nodes = [];

    /// <summary>The things the NPC can say.</summary>
    public ImmutableArray<DialogueNode> Nodes
    {
        get => _nodes;
        init => _nodes = ContentArrays.Normalize(value);
    }
}

/// <summary>One thing an NPC says, with the answers a player can give.</summary>
public sealed record DialogueNode
{
    private readonly ImmutableArray<DialogueChoice> _choices = [];
    private readonly ImmutableArray<Condition> _conditions = [];

    /// <summary>The name choices use to reach this node.</summary>
    public required string Key { get; init; }

    /// <summary>What the NPC says.</summary>
    public required LocalizationKey Text { get; init; }

    /// <summary>What must hold for a conversation to start here.</summary>
    public DialogueCondition When { get; init; }

    /// <summary>Additional shared conditions that must hold for a conversation to start here.</summary>
    public ImmutableArray<Condition> Conditions
    {
        get => _conditions;
        init => _conditions = ContentArrays.Normalize(value);
    }

    /// <summary>The answers. A node without choices only closes.</summary>
    public ImmutableArray<DialogueChoice> Choices
    {
        get => _choices;
        init => _choices = ContentArrays.Normalize(value);
    }
}

/// <summary>One answer a player can give.</summary>
public sealed record DialogueChoice
{
    private readonly ImmutableArray<Condition> _conditions = [];
    private readonly ImmutableArray<Effect> _effects = [];

    /// <summary>The words of the answer.</summary>
    public required LocalizationKey Text { get; init; }

    /// <summary>What must hold for the answer to be offered.</summary>
    public DialogueCondition When { get; init; }

    /// <summary>Additional shared conditions that must hold for the answer to be offered.</summary>
    public ImmutableArray<Condition> Conditions
    {
        get => _conditions;
        init => _conditions = ContentArrays.Normalize(value);
    }

    /// <summary>Shared effects applied when the player chooses this answer.</summary>
    public ImmutableArray<Effect> Effects
    {
        get => _effects;
        init => _effects = ContentArrays.Normalize(value);
    }

    /// <summary>The key of the node said next, or <see langword="null"/> to end the conversation.</summary>
    public string? Next { get; init; }

    /// <summary>Whether the answer opens the shop of the NPC.</summary>
    public bool OpensShop { get; init; }

    /// <summary>The quest the answer accepts.</summary>
    public ContentId<QuestDefinition>? StartsQuest { get; init; }

    /// <summary>The quest the answer hands in, paying its reward.</summary>
    public ContentId<QuestDefinition>? FinishesQuest { get; init; }

    /// <summary>
    /// Why the choice cannot be picked, such as "needs Strength 15". With it, a choice whose conditions
    /// fail is shown locked; without it, the choice is hidden.
    /// </summary>
    public LocalizationKey LockedText { get; init; }
}

/// <summary>What must be true about a player. The default is always true.</summary>
/// <param name="Quest">A quest to ask about, or <see langword="null"/>.</param>
/// <param name="Is">The state that quest must be in.</param>
/// <param name="MinLevel">The lowest level that passes.</param>
public readonly record struct DialogueCondition(ContentId<QuestDefinition>? Quest, QuestState Is = default, int MinLevel = 0);

/// <summary>Where a player stands with a quest.</summary>
public enum QuestState
{
    /// <summary>Not accepted, and the player may accept it.</summary>
    Available = 0,

    /// <summary>Accepted, with objectives still open.</summary>
    Active = 1,

    /// <summary>Accepted and every objective met: it can be handed in.</summary>
    Ready = 2,

    /// <summary>Handed in.</summary>
    Done = 3,

    /// <summary>Not accepted, and the player does not meet its requirements yet.</summary>
    Locked = 4,
}
