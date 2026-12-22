using CryBits.Core.Math;
using CryBits.Contracts.Modules;
using CryBits.Simulation.Modules;
using CryBits.Contracts.Components;
using CryBits.Simulation.Scheduling;
using Mining.Shared;

namespace Mining.Server;

/// <summary>What a game can tune without changing the module.</summary>
public sealed record MiningOptions(int ExperiencePerLevel = 100, int ReachInTiles = 1, int CooldownTicks = 20);

[System(Name = "mygame.mining", Reads = [typeof(MiningSkill), typeof(OreNode), typeof(Position)], Writes = [typeof(MiningSkill)])]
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
            // Everything in the command came from a client: check that it exists, that the player is close
            // enough, and that they are not mining faster than the game allows.
            var node = sent.Command.Node;
            if (!world.Entities.IsAlive(sent.Actor) || !world.Entities.IsAlive(node)
                || !world.Has<MiningSkill>(sent.Actor) || !world.Has<OreNode>(node)
                || !world.Has<Position>(sent.Actor) || !world.Has<Position>(node)
                || !InReach(world.Read<Position>(sent.Actor), world.Read<Position>(node))
                || !ores.TryGet(world.Read<OreNode>(node).Ore, out var ore)
                || world.Read<MiningSkill>(sent.Actor).Level < ore.RequiredLevel
                || world.Read<MiningSkill>(sent.Actor).ReadyAt > context.Tick.Tick.Value)
            {
                continue;
            }

            using var skill = world.Write<MiningSkill>(sent.Actor);
            var experience = skill.Value.Experience + ore.Experience;
            skill.Value = new MiningSkill(
                skill.Value.Level + (experience / options.ExperiencePerLevel),
                experience % options.ExperiencePerLevel,
                context.Tick.Tick.Value + options.CooldownTicks);
        }
    }

    // World units are integers, so server and replay agree. Long keeps the subtraction from overflowing.
    private bool InReach(in Position from, in Position to)
    {
        long reach = (long)options.ReachInTiles * WorldUnits.PerTile;
        return from.Map == to.Map
            && Math.Abs((long)from.World.X - to.World.X) <= reach
            && Math.Abs((long)from.World.Y - to.World.Y) <= reach;
    }
}

public sealed class MiningServer(MiningOptions options) : IServerModule
{
    public MiningServer()
        : this(new MiningOptions())
    {
    }

    public void Configure(ServerBuilder server) => server
        .AddSystem(() => new MiningSystem(options))
        .AddEffectHandler(
            new KnockbackHandler(),
            reads: [typeof(Position)],
            writes: [typeof(Position)]);
}
