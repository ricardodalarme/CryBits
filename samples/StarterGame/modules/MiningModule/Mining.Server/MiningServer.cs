using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Collision;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Effects;
using CryBits.Gameplay.Server.Events;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Scheduling;
using Mining.Shared;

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
    Writes = [typeof(Position), typeof(MovementState), typeof(VitalPools), typeof(NpcState), typeof(OreNode)]
)]
public sealed class OreNodeSpawnSystem : ISystem
{
    private const int FirstSpawnIndex = 100_000;

    private MapCatalogCollision? _collision;
    private ContentSnapshot? _collisionContent;

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        var ores = context.Content.Definitions.Get<OreDefinition>();
        if (ores.Count == 0 || !context.Content.Definitions.Npcs.TryGet(MiningContent.NodeDefinition, out _))
        {
            return;
        }

        var maps = context.Content.Maps.All;
        var existing = ExistingKeys(world);
        var collision = GetCollision(context);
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
                    var ore = ores.All[nextOre % ores.Count];
                    nextOre++;
                    var tile = new TilePosition(origin.X + offset, origin.Y);
                    if (
                        !map.Definition.Contains(tile)
                        || collision.IsBlocked(map.Definition.Id, tile, EntityHandle.None)
                    )
                    {
                        continue;
                    }

                    var key = DeterministicEntityKeys.ForNpcSlot(
                        context.Tick.WorldSeed,
                        context.Random.Zone,
                        Tick.Zero,
                        FirstSpawnIndex + index
                    );
                    if (existing.Contains(key))
                    {
                        continue;
                    }

                    var position = new Position(map.Definition.Id, tile.ToWorldCenter(), Direction.Down);
                    var handle = world.Create(key);
                    world.Add(handle, position);
                    world.Add(handle, new MovementState(0, MovementMode.Walk, 0, Moving: false));
                    world.Add(handle, new VitalPools(1000, 0, 1000, 0));
                    world.Add(handle, new NpcState(MiningContent.NodeDefinition, EntityHandle.None, index, 0));
                    world.Add(handle, new OreNode(ore.Id));
                    context.Spatial.Add(handle, position, collidable: false);
                    existing.Add(key);
                }
            }
        }
    }

    private static HashSet<EntityKey> ExistingKeys(World world)
    {
        var keys = new HashSet<EntityKey>();
        foreach (var handle in world.Entities.Alive())
        {
            keys.Add(world.Entities.Key(handle));
        }

        return keys;
    }

    private MapCatalogCollision GetCollision(in SystemContext context)
    {
        if (_collision is null || !ReferenceEquals(_collisionContent, context.Content))
        {
            _collisionContent = context.Content;
            _collision = new MapCatalogCollision(context.Content.Maps);
        }

        return _collision;
    }
}

/// <summary>
/// Puts the sample's knockback hammer in a new player's bag, so there is something to try the module's
/// effect with.
/// </summary>
/// <remarks>
/// It runs before the simulation phase, where the built-in inventory system writes the bag. A player with
/// no <see cref="MiningSkill"/> is new: <see cref="MiningSystem"/> adds the skill later in the same tick.
/// </remarks>
[System(
    Name = "mygame.starter_hammer",
    Phase = SystemPhase.PreSimulation,
    Reads = [typeof(PlayerProfile), typeof(MiningSkill), typeof(InventoryState)],
    Writes = [typeof(InventoryState)]
)]
public sealed class StarterHammerSystem : ISystem
{
    public void Execute(in SystemContext context)
    {
        if (!context.Content.Definitions.Items.TryGet(MiningContent.KnockbackHammer, out _))
        {
            return;
        }

        var world = context.World;
        foreach (var player in world.Query<PlayerProfile>())
        {
            if (world.Has<MiningSkill>(player) || !world.Has<InventoryState>(player))
            {
                continue;
            }

            var inventory = world.Read<InventoryState>(player);
            var free = -1;
            var held = false;
            for (var slot = 0; slot < context.Content.Rules.Sizes.BagSlots; slot++)
            {
                var stack = inventory.GetSlot(slot);
                held |= stack.Item == MiningContent.KnockbackHammer;
                if (free < 0 && stack.IsEmpty)
                {
                    free = slot;
                }
            }

            if (!held && free >= 0)
            {
                using var write = world.Write<InventoryState>(player);
                write.Value = inventory.WithSlot(free, new ItemStack(MiningContent.KnockbackHammer, 1));
            }
        }
    }
}

/// <summary>The mining rules of the sample module: starts players at level 1 and answers mine commands.</summary>
[System(
    Name = "mygame.mining",
    Reads = [typeof(MiningSkill), typeof(OreNode), typeof(Position), typeof(PlayerProfile), typeof(VitalPools)],
    Writes = [typeof(MiningSkill)],
    // Events train miners too, with TrainMiningCommand, so the two writers of MiningSkill need an order.
    // Running before the simulation gives one without naming a system a game may leave out.
    Phase = SystemPhase.PreSimulation,
    After = [typeof(StarterHammerSystem)]
)]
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

        // The cooldown is a countdown so a saved character keeps how long is left rather than an old
        // server's absolute tick.
        foreach (var player in world.Query<MiningSkill>())
        {
            var current = world.Read<MiningSkill>(player);
            if (current.CooldownTicksRemaining > 0)
            {
                using var write = world.Write<MiningSkill>(player);
                write.Value = current with { CooldownTicksRemaining = current.CooldownTicksRemaining - 1 };
            }
        }

        foreach (ref readonly var sent in commands.Get<PlayerCommand<Mine>>())
        {
            // Everything in the command came from a client: check that it exists, that the player is alive
            // and close enough, and that they are not mining faster than the game allows. A refusal is a
            // CommandRejectedEvent, never a silent skip.
            var node = sent.Command.Node;
            if (
                !world.Entities.IsAlive(sent.Actor)
                || !world.Has<MiningSkill>(sent.Actor)
                || !world.Has<Position>(sent.Actor)
                || (world.Has<VitalPools>(sent.Actor) && world.Read<VitalPools>(sent.Actor).Hp <= 0)
            )
            {
                ModuleCommands.Reject(context, sent, CommandRejectionReason.InvalidState);
                continue;
            }

            if (!world.Entities.IsAlive(node) || !world.Has<OreNode>(node) || !world.Has<Position>(node))
            {
                ModuleCommands.Reject(context, sent, CommandRejectionReason.UnknownTarget);
                continue;
            }

            if (!InReach(world.Read<Position>(sent.Actor), world.Read<Position>(node)))
            {
                ModuleCommands.Reject(context, sent, CommandRejectionReason.OutOfRangeTarget);
                continue;
            }

            if (!ores.TryGet(world.Read<OreNode>(node).Ore, out var ore))
            {
                ModuleCommands.Reject(context, sent, CommandRejectionReason.UnknownTarget);
                continue;
            }

            if (world.Read<MiningSkill>(sent.Actor).Level < ore.RequiredLevel)
            {
                ModuleCommands.Reject(context, sent, "mining.too_hard");
                continue;
            }

            if (world.Read<MiningSkill>(sent.Actor).CooldownTicksRemaining > 0)
            {
                ModuleCommands.Reject(context, sent, CommandRejectionReason.OnCooldown);
                continue;
            }

            var oreId = world.Read<OreNode>(node).Ore;
            using var skill = world.Write<MiningSkill>(sent.Actor);
            var experience = skill.Value.Experience + ore.Experience;
            skill.Value = new MiningSkill(
                skill.Value.Level + (experience / options.ExperiencePerLevel),
                experience % options.ExperiencePerLevel,
                options.CooldownTicks
            );

            context.Events?.Emit(
                new ToPlayer<Mined>(
                    sent.Actor,
                    new Mined(skill.Value.Level, skill.Value.Experience, ore.Experience, oreId)
                )
            );
        }
    }

    // A player stopped anywhere in a tile may use a node on that tile or beside it. Comparing tiles,
    // not exact world centres, keeps the whole neighbouring tile in reach after normal walking.
    private bool InReach(in Position from, in Position to)
    {
        if (from.Map != to.Map)
        {
            return false;
        }

        long reach = options.ReachInTiles;
        return Math.Abs((long)from.Tile.X - to.Tile.X) <= reach && Math.Abs((long)from.Tile.Y - to.Tile.Y) <= reach;
    }
}

/// <summary>Decides <see cref="MiningLevelCondition"/>.</summary>
public sealed class MiningLevelHandler : IConditionHandler<MiningLevelCondition>
{
    /// <inheritdoc />
    public bool Evaluate(in ConditionContext context, MiningLevelCondition condition) =>
        context.World.Has<MiningSkill>(context.Actor)
        && context.World.Read<MiningSkill>(context.Actor).Level >= condition.Level;
}

/// <summary>Runs <see cref="TrainMiningCommand"/>.</summary>
public sealed class TrainMiningHandler(MiningOptions options) : IEventCommandHandler<TrainMiningCommand>
{
    /// <inheritdoc />
    public EventCommandResult Run(in EventCommandContext context, TrainMiningCommand command)
    {
        var actor = context.Actor;
        if (!context.World.Has<MiningSkill>(actor))
        {
            return EventCommandResult.Next;
        }

        using var skill = context.World.Write<MiningSkill>(actor);
        var experience = skill.Value.Experience + Math.Max(0, command.Experience);
        skill.Value = skill.Value with
        {
            Level = skill.Value.Level + (experience / options.ExperiencePerLevel),
            Experience = experience % options.ExperiencePerLevel,
        };
        return EventCommandResult.Next;
    }
}

public sealed class MiningServer(MiningOptions options) : IServerModule
{
    public MiningServer()
        : this(new MiningOptions()) { }

    public void Configure(ServerBuilder server) =>
        server
            .AddSystem(() => new MiningSystem(options))
            .AddSystem<OreNodeSpawnSystem>()
            .AddSystem<StarterHammerSystem>()
            .AddConditionHandler(new MiningLevelHandler())
            .AddEventCommandHandler(new TrainMiningHandler(options), typeof(MiningSkill))
            .AddEffectHandler(new KnockbackHandler(), reads: [typeof(Position)], writes: [typeof(Position)]);
}
