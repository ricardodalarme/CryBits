using CryBits.Modules;
using CryBits.Modules.Server;
using CryBits.Simulation.Scheduling;
using Mining.Shared;

namespace Mining.Server;

/// <summary>What a game can tune without changing the module.</summary>
public sealed record MiningOptions(int ExperiencePerLevel = 100);

[System(Name = "mygame.mining", Reads = [typeof(MiningSkill), typeof(OreNode)], Writes = [typeof(MiningSkill)])]
[Handles(typeof(Mine))]
public sealed class MiningSystem(MiningOptions options) : ISystem
{
    public void Execute(in SystemContext context)
    {
        if (context.Commands is not { } commands)
        {
            return;
        }

        var world = context.World;
        var ores = context.Content.Definitions.Get<OreDefinition>();
        foreach (ref readonly var sent in commands.Get<PlayerCommand<Mine>>())
        {
            var node = sent.Command.Node;
            if (!world.Entities.IsAlive(sent.Actor) || !world.Entities.IsAlive(node)
                || !world.Has<MiningSkill>(sent.Actor) || !world.Has<OreNode>(node)
                || !ores.TryGet(world.Read<OreNode>(node).Ore, out var ore)
                || world.Read<MiningSkill>(sent.Actor).Level < ore.RequiredLevel)
            {
                continue;
            }

            using var skill = world.Write<MiningSkill>(sent.Actor);
            var experience = skill.Value.Experience + ore.Experience;
            skill.Value = new MiningSkill(
                skill.Value.Level + (experience / options.ExperiencePerLevel),
                experience % options.ExperiencePerLevel);
        }
    }
}

public sealed class MiningServer(MiningOptions options) : IServerModule
{
    public MiningServer()
        : this(new MiningOptions())
    {
    }

    public void Configure(ServerBuilder server) => server.AddSystem(() => new MiningSystem(options));
}
