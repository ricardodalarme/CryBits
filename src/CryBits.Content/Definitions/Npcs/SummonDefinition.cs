using CryBits.Core.Ids;

namespace CryBits.Content.Definitions.Npcs;

/// <summary>Where a summon stays while it has no enemy to fight.</summary>
public enum SummonOrder : byte
{
    /// <summary>Keeps close to its owner and follows when the owner moves away.</summary>
    Follow = 0,

    /// <summary>Stays where it appeared, like a turret or a totem.</summary>
    Stay = 1,
}

/// <summary>
/// A temporary creature, turret or totem called by a summon effect. Its look, movement and attack come from
/// an NPC template; its combat attributes come from its owner.
/// </summary>
[FormType(
    TextKey = "summon",
    NameHelp = "The name makers see in the summon's definition.",
    DescriptionHelp = "A sentence about what the summon does.",
    Groups = ["General", "Behavior", "Limits"]
)]
[Definition("summon", List = "summons", Title = "Summons")]
public sealed record SummonDefinition : Definition<SummonDefinition>
{
    /// <summary>The longest a summon may stay, in ticks (ten minutes at 30 Hz).</summary>
    public const int MaxDurationTicks = 30 * 600;

    /// <summary>The most live summons of one definition one owner may have.</summary>
    public const int MaxPerOwnerLimit = 32;

    /// <summary>
    /// The NPC template whose picture, speed and attack shape the summon uses. Its combat attributes come
    /// from the owner instead of this template's stats.
    /// </summary>
    [Form(
        "NPC template",
        "The NPC whose picture, movement speed and attack the summon uses. Its combat attributes come from the owner.",
        Group = "General",
        Required = true
    )]
    public ContentId<NpcDefinition> Npc { get; init; }

    /// <summary>How long the summon stays before it disappears, in ticks.</summary>
    [Form(
        "Duration",
        "How long the summon stays before it disappears.",
        Group = "Limits",
        Min = 1,
        Max = MaxDurationTicks,
        Start = 600,
        Unit = FormUnit.Ticks
    )]
    public int DurationTicks { get; init; } = 600;

    /// <summary>The most live summons of this definition one owner may have at once.</summary>
    [Form(
        "Most per owner",
        "The most live summons of this kind one owner may have at once.",
        Group = "Limits",
        Min = 1,
        Max = MaxPerOwnerLimit
    )]
    public int MaxPerOwner { get; init; } = 1;

    /// <summary>Whether the summon follows its owner or stays where it appeared.</summary>
    [Form(
        "Order",
        "Follow keeps the summon near its owner. Stay keeps it where it appeared, like a turret or totem.",
        Group = "Behavior"
    )]
    public SummonOrder Order { get; init; } = SummonOrder.Follow;

    /// <summary>Whether the summon attacks whoever its owner last attacked.</summary>
    [Form("Attacks my target", "When on, the summon attacks whoever its owner last attacked.", Group = "Behavior")]
    public bool AttacksOwnerTarget { get; init; } = true;
}
