using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Contracts.Modules;

namespace Mining.Shared;

/// <summary>A character's mining skill, and the tick from which they may mine again.</summary>
[Component("mygame.mining")]
public readonly record struct MiningSkill(int Level, int Experience, long ReadyAt = 0);

/// <summary>A kind of ore, one file each under <c>definitions/mygame.ore/</c>.</summary>
[Definition("mygame.ore")]
public sealed record OreDefinition : Definition<OreDefinition>, IValidatedDefinition
{
    public required int Experience { get; init; }

    public int RequiredLevel { get; init; } = 1;

    public ContentId<ItemDefinition>? Drop { get; init; }

    public IEnumerable<string> Validate() =>
        Experience > 0 ? [] : ["field 'experience' must be above zero."];
}

/// <summary>Something that can be mined. It also needs a <c>Position</c>.</summary>
[Component("mygame.ore_node")]
public readonly record struct OreNode(ContentId<OreDefinition> Ore);

/// <summary>A player asks to mine a node.</summary>
[Command("mygame.mine")]
public readonly partial record struct Mine(EntityHandle Node);

/// <summary>The server reports that a player mined an ore node.</summary>
[Event("mygame.mined")]
public readonly partial record struct Mined(
    int Level,
    int Experience,
    int ExperienceGained,
    ContentId<OreDefinition> Ore)
{
    /// <inheritdoc />
    public override string ToString() =>
        $"Mined ore (+{ExperienceGained} experience, mining level {Level}).";
}

public sealed class MiningShared : IGameModule
{
    public void Configure(GameBuilder game) => game
        .AddDefinition<OreDefinition>()
        .AddComponent<MiningSkill>()
        .AddComponent<OreNode>()
        .AddCommand<Mine>()
        .AddEvent<Mined>();
}
