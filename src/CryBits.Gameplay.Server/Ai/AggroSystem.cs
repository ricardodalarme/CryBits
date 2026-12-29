using CryBits.Content.Maps;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Combat;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Cutscenes;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Summons;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Ai;

/// <summary>
/// The authoritative aggro selection of a zone's non-player characters.
/// </summary>
/// <remarks>
/// <para>
/// The system runs in <see cref="SystemPhase.Simulation"/> before the NPC brain. An aggressive or fleeing
/// NPC selects the closest living player of its map inside the definition's
/// <see cref="Content.Definitions.Npcs.NpcDefinition.AggroRangeTiles"/>. Distance is the Chebyshev tile
/// distance; an exact tie is broken by the ascending handle index, then the lower
/// handle, so the choice is independent of query order. The system draws no randomness.
/// </para>
/// <para>
/// Aggro drops when the NPC dies, when the target dies or leaves the zone through a
/// <see cref="ZoneTransfer"/>, when the target changes map, and when the target leaves the aggro range. A
/// dead NPC keeps no target: the death system clears it in the same tick, and this system never revives
/// it.
/// </para>
/// <para>
/// The component write happens only when the selected target or the fixed threat value changes, so a
/// stable target does not bump the component revision every tick. <see cref="Aggro.LastUpdatedTick"/>
/// records the tick the current target was acquired. The threat value is the fixed
/// <see cref="BaseThreat"/>; W4-J can layer party threat on top without changing this contract.
/// </para>
/// </remarks>
[System(
    Name = "rpg.aggro",
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(Position),
        typeof(VitalPools),
        typeof(NpcState),
        typeof(PlayerProfile),
        typeof(ZoneTransfer),
        typeof(NpcMind),
        typeof(Spawn),
        typeof(CutsceneWatch),
        typeof(SummonState),
    ],
    Writes = [typeof(Aggro), typeof(NpcMind), typeof(VitalPools)],
    Cadence = 1
)]
public sealed class AggroSystem : ISystem
{
    /// <summary>The threat recorded for a plain proximity target.</summary>
    public const int BaseThreat = 1;

    /// <summary>How far, in tiles, someone who hurt an NPC is still pursued at least.</summary>
    public const int ThreatRangeTiles = 10;

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        var tick = context.Tick.Tick.Value;

        foreach (var handle in world.Query<NpcState, Position>())
        {
            var npc = world.Read<NpcState>(handle);
            if (world.Components.TryGet<SummonState>(out _) && world.Has<SummonState>(handle))
            {
                continue;
            }

            var aggro = world.Has<Aggro>(handle) ? world.Read<Aggro>(handle) : new Aggro(EntityHandle.None, 0, 0);

            if (
                !world.Has<VitalPools>(handle)
                || world.Read<VitalPools>(handle).IsDead
                || npc.RespawnTick != 0
                || !context.Content.Definitions.Npcs.TryGet(npc.Definition, out var definition)
            )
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

            if (GivesUp(context, world, handle, position, definition, aggro))
            {
                Clear(world, handle, aggro);
                continue;
            }

            // Whoever watches a scene is left alone: who was after them goes home instead of waiting by them.
            if (aggro.HasTarget && IsWatching(world, aggro.Target))
            {
                SendHome(context, world, handle);
                Clear(world, handle, aggro);
                continue;
            }

            var feared = MostFeared(context.Content.Maps, world, handle, position, definition, aggro.Target);
            if (!feared.IsNone)
            {
                Target(world, handle, aggro, feared, tick);
                continue;
            }

            // Only the temperaments that react on sight look for someone who did nothing.
            var seesPlayers =
                definition.Behavior
                is Content.Definitions.Npcs.NpcBehavior.Aggressive
                    or Content.Definitions.Npcs.NpcBehavior.Flee;
            if ((!seesPlayers && definition.Enemies.IsDefaultOrEmpty) || definition.AggroRangeTiles <= 0)
            {
                Clear(world, handle, aggro);
                continue;
            }

            var best = EntityHandle.None;
            var bestDistance = long.MaxValue;

            if (!definition.Enemies.IsDefaultOrEmpty)
            {
                foreach (var candidate in world.Query<NpcState, Position>())
                {
                    if (
                        candidate == handle
                        || world.Read<NpcState>(candidate).RespawnTick != 0
                        || Factions.Of(context.Content, world, candidate) is not { } other
                        || !Factions.Hunts(definition, other)
                        || !world.Has<VitalPools>(candidate)
                        || world.Read<VitalPools>(candidate).IsDead
                        || FightRules.IsUntouchable(context.Content, world, candidate)
                    )
                    {
                        continue;
                    }

                    var at = world.Read<Position>(candidate);
                    var apart = ChebyshevDistance(position.Tile, at.Tile);
                    if (
                        at.Map == position.Map
                        && Floors.Meet(context.Content.Maps, position, at)
                        && apart <= definition.AggroRangeTiles
                        && (apart < bestDistance || (apart == bestDistance && candidate.Index < best.Index))
                    )
                    {
                        best = candidate;
                        bestDistance = apart;
                    }
                }
            }

            foreach (var candidate in world.Query<PlayerProfile, Position>())
            {
                if (
                    !seesPlayers
                    || candidate == handle
                    || !world.Has<VitalPools>(candidate)
                    || world.Read<VitalPools>(candidate).IsDead
                    || NpcSight.Apart(world, handle, candidate)
                    || IsWatching(world, candidate)
                    || HasPendingTransfer(world, candidate)
                )
                {
                    continue;
                }

                var targetPosition = world.Read<Position>(candidate);
                if (targetPosition.Map != position.Map || !Floors.Meet(context.Content.Maps, position, targetPosition))
                {
                    continue;
                }

                var distance = ChebyshevDistance(position.Tile, targetPosition.Tile);
                if (distance > definition.AggroRangeTiles)
                {
                    continue;
                }

                if (
                    distance < bestDistance
                    || (distance == bestDistance && (best.IsNone || candidate.Index < best.Index))
                )
                {
                    best = candidate;
                    bestDistance = distance;
                }
            }

            if (best.IsNone)
            {
                Clear(world, handle, aggro);
                continue;
            }

            Target(world, handle, aggro, best, tick);
        }
    }

    private static void Target(World world, EntityHandle handle, in Aggro aggro, EntityHandle target, long tick)
    {
        if (aggro.Target != target || aggro.Threat != BaseThreat)
        {
            using var write = world.Write<Aggro>(handle);
            write.Value = new Aggro(target, BaseThreat, tick);
        }
    }

    // A way home that is shut must not leave it beyond harm for good.
    private const int ReturnSeconds = 20;

    /// <summary>
    /// Starts or ends the walk back of an NPC that was led too far from where it appeared. It heals and
    /// forgets everyone, and nothing can harm it until it is back.
    /// </summary>
    private static bool GivesUp(
        in SystemContext context,
        World world,
        EntityHandle handle,
        in Position position,
        Content.Definitions.Npcs.NpcDefinition definition,
        in Aggro aggro
    )
    {
        var tick = context.Tick.Tick.Value;
        if (!world.Has<NpcMind>(handle))
        {
            return false;
        }

        var mind = world.Read<NpcMind>(handle);
        var spawn = world.Has<Spawn>(handle) ? world.Read<Spawn>(handle) : default;
        var homeKnown = world.Has<Spawn>(handle) && (spawn.SpawnMap.IsEmpty || spawn.SpawnMap == position.Map);
        if (mind.Returning)
        {
            var away = homeKnown ? ChebyshevDistance(position.Tile, NpcHome.Tile(context, world, handle)) : 0;
            if (away > 1 && definition.MovementSpeed > 0 && tick < mind.ReturnBy)
            {
                return true;
            }

            using var arrived = world.Write<NpcMind>(handle);
            arrived.Value = mind.GivingUp(returnBy: 0);
            return false;
        }

        // With a night tile, the whole way between its two places is home ground.
        var night = homeKnown ? NpcHome.Placement(context, world, handle)?.NightPosition : null;
        var strayed = homeKnown ? FromRoute(position.Tile, spawn.SpawnTile, night ?? spawn.SpawnTile) : 0;
        if (
            definition.LeashTiles <= 0
            || strayed <= definition.LeashTiles
            || (!aggro.HasTarget && MostAngry(mind) == 0)
        )
        {
            return false;
        }

        SendHome(context, world, handle);
        return true;
    }

    // It walks back healed and forgets everyone; nothing can harm it until it arrives.
    private static void SendHome(in SystemContext context, World world, EntityHandle handle)
    {
        if (!world.Has<NpcMind>(handle))
        {
            return;
        }

        var mind = world.Read<NpcMind>(handle);
        using (var write = world.Write<NpcMind>(handle))
        {
            write.Value = mind.GivingUp(
                returnBy: context.Tick.Tick.Value + ((long)ReturnSeconds * context.Tick.Rate.Hertz)
            );
        }

        var vitals = world.Read<VitalPools>(handle);
        using (var write = world.Write<VitalPools>(handle))
        {
            write.Value = vitals with { Hp = vitals.MaxHp, Mp = vitals.MaxMp };
        }
    }

    private static bool IsWatching(World world, EntityHandle handle) =>
        world.Has<CutsceneWatch>(handle) && world.Read<CutsceneWatch>(handle) is { IsWatching: true, Exposed: false };

    // Chebyshev distance to the rectangle spanned by two tiles.
    private static int FromRoute(TilePosition tile, TilePosition one, TilePosition other) =>
        Math.Max(
            Math.Max(0, Math.Max(Math.Min(one.X, other.X) - tile.X, tile.X - Math.Max(one.X, other.X))),
            Math.Max(0, Math.Max(Math.Min(one.Y, other.Y) - tile.Y, tile.Y - Math.Max(one.Y, other.Y)))
        );

    private static int MostAngry(in NpcMind mind)
    {
        var most = 0;
        foreach (var entry in mind.Threat)
        {
            if (!entry.Foe.IsNone)
            {
                most = Math.Max(most, entry.Amount);
            }
        }

        return most;
    }

    /// <summary>
    /// The foe the NPC is angriest at, forgetting those who died or left. It keeps its current target until
    /// another is clearly more feared, so it does not turn back and forth.
    /// </summary>
    private static EntityHandle MostFeared(
        MapCatalog maps,
        World world,
        EntityHandle handle,
        in Position position,
        Content.Definitions.Npcs.NpcDefinition definition,
        EntityHandle current
    )
    {
        if (!world.Has<NpcMind>(handle))
        {
            return EntityHandle.None;
        }

        var mind = world.Read<NpcMind>(handle);
        var reach = Math.Max(definition.AggroRangeTiles, ThreatRangeTiles);
        var best = EntityHandle.None;
        var bestAmount = 0;
        var currentAmount = 0;
        var next = mind;
        foreach (var entry in mind.Threat)
        {
            if (entry.Foe.IsNone)
            {
                continue;
            }

            var foe = entry.Foe;
            if (
                !world.Entities.IsAlive(foe)
                || !world.Has<Position>(foe)
                || !world.Has<VitalPools>(foe)
                || world.Read<VitalPools>(foe).IsDead
                || HasPendingTransfer(world, foe)
                || IsWatching(world, foe)
                || NpcSight.Apart(world, handle, foe)
                || world.Read<Position>(foe).Map != position.Map
                || !Floors.Meet(maps, position, world.Read<Position>(foe))
                || ChebyshevDistance(position.Tile, world.Read<Position>(foe).Tile) > reach
            )
            {
                next = next.Forgetting(foe);
                continue;
            }

            if (foe == current)
            {
                currentAmount = entry.Amount;
            }

            if (entry.Amount > bestAmount || (entry.Amount == bestAmount && foe.Index < best.Index))
            {
                (best, bestAmount) = (foe, entry.Amount);
            }
        }

        if (next != mind)
        {
            using var write = world.Write<NpcMind>(handle);
            write.Value = next;
        }

        return currentAmount > 0 && (long)bestAmount * 100 <= (long)currentAmount * 110 ? current : best;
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
