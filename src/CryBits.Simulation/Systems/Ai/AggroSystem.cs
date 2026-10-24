using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;
using VitalsComponent = CryBits.Simulation.Contracts.Components.Vitals;

namespace CryBits.Simulation.Systems.Ai;

/// <summary>
/// The authoritative aggro selection of a zone's non-player characters.
/// </summary>
/// <remarks>
/// <para>
/// The system runs in <see cref="SystemPhase.Simulation"/> before the NPC brain. An aggressive or fleeing
/// NPC selects the closest living player of its map inside the definition's
/// <see cref="CryBits.Content.Definitions.NpcDefinition.AggroRangeTiles"/>. Distance is the Chebyshev tile
/// distance; an exact tie is broken by the ascending <see cref="EntityKey"/> ordinal, then the lower
/// handle, so the choice is independent of query order. The system draws no randomness.
/// </para>
/// <para>
/// Aggro drops when the NPC dies, when the target dies or leaves the zone through a
/// <see cref="ZoneTransfer"/>, when the target changes map, and when the target leaves the aggro range. A
/// dead NPC keeps no target: the death system clears it in the same tick, and this system never revives
/// it.
/// </para>
/// <para>
/// The component write happens only when the selected target or the recorded tick changes, so a stable
/// target does not bump the revision every tick. The threat value is the fixed
/// <see cref="BaseThreat"/>; W4-J can layer party threat on top without changing this contract.
/// </para>
/// </remarks>
[System(
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(Position),
        typeof(VitalsComponent),
        typeof(NpcState),
        typeof(PlayerProfile),
        typeof(ZoneTransfer),
    ],
    Writes = [typeof(Aggro)],
    Cadence = 1)]
public sealed class AggroSystem : ISystem
{
    /// <summary>The threat recorded for a plain proximity target.</summary>
    public const int BaseThreat = 1;

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        var tick = context.Tick.Tick.Value;

        foreach (var handle in world.Query<NpcState, Position>())
        {
            var npc = world.Read<NpcState>(handle);
            var aggro = world.Has<Aggro>(handle)
                ? world.Read<Aggro>(handle)
                : new Aggro(EntityHandle.None, 0, 0);

            if (!world.Has<VitalsComponent>(handle)
                || world.Read<VitalsComponent>(handle).IsDead
                || npc.RespawnTick != 0
                || !context.Content.Definitions.Npcs.TryGet(npc.Definition, out var definition)
                || definition.Behavior is not (CryBits.Content.Definitions.NpcBehavior.Aggressive
                    or CryBits.Content.Definitions.NpcBehavior.Flee)
                || definition.AggroRangeTiles <= 0)
            {
                Clear(world, handle, aggro);
                continue;
            }

            var position = world.Read<Position>(handle);
            if (HasPendingTransfer(world, handle))
            {
                Clear(world, handle, aggro);
                continue;
            }

            var best = EntityHandle.None;
            var bestKey = EntityKey.Empty;
            var bestDistance = long.MaxValue;

            foreach (var candidate in world.Query<PlayerProfile, Position>())
            {
                if (candidate == handle
                    || !world.Has<VitalsComponent>(candidate)
                    || world.Read<VitalsComponent>(candidate).IsDead
                    || HasPendingTransfer(world, candidate))
                {
                    continue;
                }

                var targetPosition = world.Read<Position>(candidate);
                if (targetPosition.Map != position.Map)
                {
                    continue;
                }

                var distance = ChebyshevDistance(position.Tile, targetPosition.Tile);
                if (distance > definition.AggroRangeTiles)
                {
                    continue;
                }

                var key = world.Entities.Key(candidate);
                if (distance < bestDistance
                    || (distance == bestDistance && key.CompareTo(bestKey) < 0))
                {
                    best = candidate;
                    bestKey = key;
                    bestDistance = distance;
                }
            }

            if (best.IsNone)
            {
                Clear(world, handle, aggro);
                continue;
            }

            if (aggro.Target != best || aggro.LastUpdatedTick != tick || aggro.Threat != BaseThreat)
            {
                using var write = world.Write<Aggro>(handle);
                write.Value = new Aggro(best, BaseThreat, tick);
            }
        }
    }

    /// <summary>Clears an existing target; a target-free component is left untouched.</summary>
    private static void Clear(World world, EntityHandle handle, in Aggro aggro)
    {
        if (!world.Has<Aggro>(handle) || !aggro.HasTarget)
        {
            return;
        }

        using var write = world.Write<Aggro>(handle);
        write.Value = new Aggro(EntityHandle.None, 0, 0);
    }

    /// <summary>Determines whether an entity has committed to leaving the zone.</summary>
    private static bool HasPendingTransfer(World world, EntityHandle handle) =>
        world.Has<ZoneTransfer>(handle) && world.Read<ZoneTransfer>(handle).HasTarget;

    /// <summary>Computes the Chebyshev tile distance without overflowing.</summary>
    private static long ChebyshevDistance(TilePosition left, TilePosition right)
    {
        var dx = Math.Abs((long)left.X - right.X);
        var dy = Math.Abs((long)left.Y - right.Y);
        return Math.Max(dx, dy);
    }
}
