namespace CryBits.Content.Definitions;

/// <summary>A trade a character gets better at by doing it, such as smithing or herbalism.</summary>
[FormType(
    TextKey = "profession",
    NameHelp = "The name players see.",
    DescriptionHelp = "A short sentence about the profession.",
    Groups = ["General", "Levels"]
)]
[Definition("profession", List = "professions", Title = "Professions")]
public sealed record ProfessionDefinition : Definition<ProfessionDefinition>
{
    /// <summary>The most professions a game can have, so every character has room for all of them.</summary>
    public const int MaxProfessions = 8;

    /// <summary>The highest level a profession can have.</summary>
    public const int HighestLevel = 1000;

    /// <summary>The most experience a step of a level can cost.</summary>
    public const int MaxStep = 100_000;

    /// <summary>The highest level a character reaches.</summary>
    [Form(
        "Highest level",
        "The level at which a character stops getting better.",
        Group = "Levels",
        Min = 1,
        Start = 10
    )]
    public int MaxLevel { get; init; } = 10;

    /// <summary>Experience for level 2; each further level costs this much more than the one before.</summary>
    [Form(
        "Experience step",
        "What level 2 costs. Level 3 costs twice as much again, and so on.",
        Group = "Levels",
        Min = 1,
        Start = 50
    )]
    public int ExperienceStep { get; init; } = 50;
}
