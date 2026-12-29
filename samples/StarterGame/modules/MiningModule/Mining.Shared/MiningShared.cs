using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace Mining.Shared;

/// <summary>Content identities and shared constants the mining parts use.</summary>
public static class MiningContent
{
    /// <summary>The starter game's NPC definition used for the visible ore node.</summary>
    public static readonly ContentId<NpcDefinition> NodeDefinition = new(
        new Guid("0198f2d4-6c1a-7b3e-9d20-0000000000a1")
    );

    /// <summary>The hammer this module's content adds, when the game was built with it.</summary>
    public static readonly ContentId<ItemDefinition> KnockbackHammer = new(
        new Guid("b1f3a2c4-5d6e-4f70-8a91-0b2c3d4e5f60")
    );
}

/// <summary>A character's mining skill, and how many server ticks remain before they may mine again.</summary>
/// <remarks>
/// The wait is stored as remaining ticks instead of an absolute tick, so saving and restarting on a
/// newer server never leaves the character waiting for an old server's tick number.
/// </remarks>
[Component("mygame.mining", Saved = true, SeenBy = Audience.Owner)]
public readonly record struct MiningSkill(int Level, int Experience, int CooldownTicksRemaining = 0);

/// <summary>A kind of ore, one file each under <c>definitions/mygame.ore/</c>.</summary>
[Definition("mygame.ore")]
public sealed record OreDefinition : Definition<OreDefinition>, IValidatedDefinition
{
    // The annotations are the help and limits the editor shows.
    [Description("Mining experience one swing gives.")]
    [Range(1, 1_000_000)]
    public required int Experience { get; init; }

    [Description("The mining level a player needs to mine it.")]
    [Range(1, 1_000)]
    public int RequiredLevel { get; init; } = 1;

    [Description("The item the ore stands for.")]
    public ContentId<ItemDefinition>? Drop { get; init; }

    public IEnumerable<string> Validate() => Experience > 0 ? [] : ["field 'experience' must be above zero."];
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
    ContentId<OreDefinition> Ore
);

public sealed class MiningShared : IGameModule
{
    public void Configure(GameBuilder game) =>
        game.AddDefinition<OreDefinition>()
            .AddWindowValue("mining.level")
            .AddWindowValue("mygame.mining.count")
            .AddWindowValue("mygame.mining.title")
            .AddWindowFlag("mygame.mining.open")
            .AddWindowAction("mygame.mine")
            .AddComponent<MiningSkill>()
            .AddComponent<OreNode>()
            .AddCommand<Mine>()
            .AddEvent<Mined>()
            .AddCondition<MiningLevelCondition>("mygame.mining_level")
            .AddEventCommand<TrainMiningCommand>("mygame.train_mining")
            .AddEffect<KnockbackEffect>(MiningEffects.KnockbackType)
            .AddRefusal("mining.too_hard", "mining.too_hard", "You are not skilled enough to mine that.");
}
