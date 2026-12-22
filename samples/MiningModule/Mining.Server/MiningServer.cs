using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Contracts.Components;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.Spawning;
using Mining.Shared;
using Vitals = CryBits.Contracts.Components.Vitals;

namespace Mining.Server;

/// <summary>What a game can tune without changing the module.</summary>
public sealed record MiningOptions(int ExperiencePerLevel = 100, int ReachInTiles = 1, int CooldownTicks = 20);

/// <summary>Spawns a few mineable nodes next to every player spawn point.</summary>
/// <remarks>
/// The nodes use the starter game's ore node definition so the client renders them through the
/// ordinary NPC snapshot path. They carry <see cref="OreNode"/> for the mining command and are keyed
/// deterministically, so a zone restart creates the same nodes and never duplicates them.
/// </remarks>
[System(
    Name = "mygame.ore_spawn",
    Phase = SystemPhase.PreSimulation,
    Reads = [],
    Writes = [typeof(Position), typeof(Movement), typeof(Vitals), typeof(NpcState), typeof(OreNode)])]
public sealed class OreNodeSpawnSystem : ISystem
{
    /// <summary>The content definition the starter game gives an ore node.</summary>
    public static readonly ContentId<NpcDefinition> NodeDefinition =
        new(new Guid("0198f2d4-6c1a-7b3e-9d20-0000000000a1"));

    private const int FirstSpawnIndex = 100_000;

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        var ores = context.Content.Definitions.Get<OreDefinition>();
        if (ores.Count == 0 || !context.Content.Definitions.Npcs.TryGet(NodeDefinition, out _))
        {
            return;
        }

        var maps = context.Content.Maps.All;
        var nextOre = 0;
        for (var mapOrdinal = 0; mapOrdinal < maps.Length; mapOrdinal++)
        {
            var map = maps[mapOrdinal];
            if (map.Definition.Zone != context.Random.Zone)
            {
                continue;
            }

            var spawns = map.Definition.Spawns;
            for (var spawnIndex = 0; spawnIndex < spawns.Length; spawnIndex++)
            {
                if (spawns[spawnIndex].Kind != SpawnKind.Player)
                {
                    continue;
                }

                var origin = spawns[spawnIndex].Position;
                for (var offset = 1; offset <= 2; offset++)
                {
                    var index = (mapOrdinal * 1000) + (spawnIndex * 10) + offset;
                    var key = DeterministicEntityKeys.ForNpcSlot(
                        context.Tick.WorldSeed,
                        context.Random.Zone,
                        Tick.Zero,
                        FirstSpawnIndex + index);
                    if (Exists(world, key))
                    {
                        nextOre++;
                        continue;
                    }

                    var ore = ores.All[nextOre % ores.Count];
                    nextOre++;
                    var tile = new TilePosition(origin.X + offset, origin.Y);
                    var position = new Position(map.Definition.Id, tile.ToWorldCenter(), Direction.Down);
                    var handle = world.Create(key);
                    world.Add(handle, position);
                    world.Add(handle, new Movement(0, MovementMode.Walk, 0, Moving: false));
                    world.Add(handle, new Vitals(1000, 0, 1000, 0));
                    world.Add(handle, new NpcState(NodeDefinition, EntityHandle.None, index, 0));
                    world.Add(handle, new OreNode(ore.Id));
                    context.Spatial.Add(handle, position, collidable: false);
                }
            }
        }
    }

    private static bool Exists(World world, EntityKey key)
    {
        foreach (var handle in world.Entities.Alive())
        {
            if (world.Entities.Key(handle).Equals(key))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>The mining rules of the sample module: starts players at level 1 and answers mine commands.</summary>
[System(
    Name = "mygame.mining",
    Reads = [typeof(MiningSkill), typeof(OreNode), typeof(Position), typeof(PlayerProfile)],
    Writes = [typeof(MiningSkill)])]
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

        // A new player starts at mining level 1. The component is added once, on the tick the player is
        // first seen, so the command below finds a skill to raise.
        foreach (var player in world.Query<PlayerProfile>())
        {
            if (!world.Has<MiningSkill>(player))
            {
                world.Add(player, new MiningSkill(1, 0));
            }
        }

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

            var oreId = world.Read<OreNode>(node).Ore;
            using var skill = world.Write<MiningSkill>(sent.Actor);
            var experience = skill.Value.Experience + ore.Experience;
            skill.Value = new MiningSkill(
                skill.Value.Level + (experience / options.ExperiencePerLevel),
                experience % options.ExperiencePerLevel,
                context.Tick.Tick.Value + options.CooldownTicks);

            context.Events?.Emit(new ToPlayer<Mined>(
                sent.Actor,
                new Mined(skill.Value.Level, skill.Value.Experience, ore.Experience, oreId)));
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
        .AddSystem<OreNodeSpawnSystem>()
        .AddEffectHandler(
            new KnockbackHandler(),
            reads: [typeof(Position)],
            writes: [typeof(Position)]);
}
