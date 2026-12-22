using CryBits.Core.Ids;
using CryBits.Modules;

namespace Mining.Shared;

/// <summary>A character's mining skill.</summary>
[Component("mygame.mining")]
public readonly record struct MiningSkill(int Level, int Experience);

/// <summary>Something that can be mined.</summary>
[Component("mygame.ore_node")]
public readonly record struct OreNode(int Experience);

/// <summary>A player asks to mine a node.</summary>
[Command("mygame.mine")]
public readonly record struct Mine(EntityHandle Node);

public sealed class MiningShared : IGameModule
{
    public void Configure(GameBuilder game) => game
        .AddComponent<MiningSkill>()
        .AddComponent<OreNode>()
        .AddCommand<Mine>();
}
