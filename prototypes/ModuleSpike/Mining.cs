using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Input;
using CryBits.Simulation.Contracts.Commands;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.Progression;
using ModuleSpike.Api;

namespace ModuleSpike.Game;

[Definition("mygame.ore")]
public sealed record OreDefinition(string Name, ContentId<ItemDefinition> Drop, int Level);

[Component("mygame.mining")]
public readonly record struct Mining(int Level, int Experience);

[Component("mygame.ore_node")]
public readonly record struct OreNode(int Experience);

[Command("mygame.mine")]
public readonly record struct Mine(EntityHandle Node);

public sealed class MiningShared : IGameModule
{
    public void Configure(GameBuilder game) => game
        .AddDefinition<OreDefinition>()
        .AddComponent<Mining>()
        .AddComponent<OreNode>()
        .AddCommand<Mine>();
}

[System(Reads = [typeof(Mining), typeof(OreNode)], Writes = [typeof(Mining)])]
public sealed class MiningSystem : ISystem
{
    public void Execute(in SystemContext context)
    {
        if (context.Commands is not { } commands)
        {
            return;
        }

        var world = context.World;
        foreach (ref readonly var sent in commands.Get<PlayerCommand<Mine>>())
        {
            var node = sent.Command.Node;
            if (!world.Entities.IsAlive(sent.Actor) || !world.Entities.IsAlive(node)
                || !world.Has<Mining>(sent.Actor) || !world.Has<OreNode>(node))
            {
                continue;
            }

            using var mining = world.Write<Mining>(sent.Actor);
            mining.Value = mining.Value with { Experience = mining.Value.Experience + world.Read<OreNode>(node).Experience };
        }
    }
}

public sealed class MiningServer : IServerModule
{
    public void Configure(ServerBuilder server) => server.AddSystem<MiningSystem>();
}

public sealed class MiningClient : IClientModule
{
    public void Configure(ClientBuilder client) => client
        .AddValue("mining.level", (Mining mining) => mining.Level)
        .BindCommand("Mine", InputControl.E, input => new Mine(input.Target));
}

// Existing engine types through the same API. They cannot carry attributes yet, so they are named here.
public sealed class ProgressionShared : IGameModule
{
    public void Configure(GameBuilder game) => game
        .AddComponent<Progression>("rpg.progression")
        .AddComponent<CryBits.Simulation.Contracts.Components.Vitals>("rpg.vitals")
        .AddComponent<PlayerProfile>("rpg.player_profile")
        .AddComponent<EquipmentState>("rpg.equipment")
        .AddCommand<AllocateStatCommand>("rpg.allocate_stat");
}

public sealed class ProgressionServer : IServerModule
{
    public void Configure(ServerBuilder server) => server.AddSystem<LevelingSystem>();
}
