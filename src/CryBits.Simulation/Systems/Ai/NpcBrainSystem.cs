using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Movement.Collision;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.Common;
using System.Diagnostics;
using MovementComponent = CryBits.Simulation.Contracts.Components.Movement;
using VitalsComponent = CryBits.Simulation.Contracts.Components.Vitals;

namespace CryBits.Simulation.Systems.Ai;

/// <summary>
/// The deterministic behaviour selection of a zone's non-player characters.
/// </summary>
/// <remarks>
/// <para>
/// The brain runs in <see cref="SystemPhase.Simulation"/> after <see cref="AggroSystem"/> and before
/// <see cref="Movement.MovementSystem"/>, so a path planned here can start its first step in the same
/// tick. It reads the authoritative position, movement, vitals, aggro, and path state and writes only
/// <see cref="NpcState"/> (the recorded focus) and <see cref="PathFollow"/> (the planned route).
/// </para>
/// <para>
/// Behaviours follow <see cref="NpcBehavior"/>: <c>Idle</c> never requests a path, <c>Wander</c> picks a
/// cardinal tile within <see cref="WanderRadiusTiles"/>, <c>Aggressive</c> pursues the aggro target's
/// cardinal neighbourhood, and <c>Flee</c> retreats from the aggro target. Wander and flee draw from
/// <see cref="RandomStream.Ai"/> through the zone's seeded streams; aggressive selection is pure. The
/// brain never attacks: player attacks stay command-driven.
/// </para>
/// <para>
/// A plan that fails (no route, blocked start or goal, node limit) clears the path and records a trace
/// diagnostic. Paths are capped at <see cref="PathFollow.Capacity"/> by
/// <see cref="NpcPathPlanner"/>; the brain replans when the truncated path finishes. No draw, tick, or
/// decision is kept in a field, so a replay reproduces the same behaviour.
/// </para>
/// </remarks>
[System(
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(Position),
        typeof(MovementComponent),
        typeof(VitalsComponent),
        typeof(NpcState),
        typeof(Aggro),
        typeof(PathFollow),
        typeof(ZoneTransfer),
    ],
    Writes = [typeof(NpcState), typeof(PathFollow)],
    After = [typeof(AggroSystem)],
    Before = [typeof(CryBits.Simulation.Systems.Movement.MovementSystem)],
    Cadence = 1)]
public sealed class NpcBrainSystem : ISystem
{
    /// <summary>The maximum Chebyshev distance of a wander destination.</summary>
    public const int WanderRadiusTiles = 3;

    /// <summary>The preferred Chebyshev distance of a flee destination.</summary>
    public const int FleeDistanceTiles = 4;

    private static readonly Direction[] CardinalOrder =
    [
        Direction.Up,
        Direction.Right,
        Direction.Down,
        Direction.Left,
    ];

    private MapCatalogCollision? _collision;
    private ContentSnapshot? _collisionContent;
    private ZoneSpatialIndex? _collisionSpatial;

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        var random = context.Random.For(context.Tick.Tick, RandomStream.Ai);
        var collision = GetCollision(context);
        Span<Direction> steps = stackalloc Direction[PathFollow.Capacity];

        foreach (var handle in world.Query<NpcState, Position>())
        {
            if (!world.Has<MovementComponent>(handle)
                || !world.Has<PathFollow>(handle)
                || (world.Has<VitalsComponent>(handle) && world.Read<VitalsComponent>(handle).IsDead))
            {
                continue;
            }

            var npc = world.Read<NpcState>(handle);
            if (npc.RespawnTick != 0
                || !context.Content.Definitions.Npcs.TryGet(npc.Definition, out var definition))
            {
                continue;
            }

            var desiredFocus = ResolveFocus(world, handle);
            if (npc.Target != desiredFocus)
            {
                using var write = world.Write<NpcState>(handle);
                write.Value = npc with { Target = desiredFocus };
            }

            var path = world.Read<PathFollow>(handle);
            if (!path.IsComplete || world.Read<MovementComponent>(handle).Moving)
            {
                continue;
            }

            if (definition.MovementSpeed <= 0)
            {
                continue;
            }

            var position = world.Read<Position>(handle);

            switch (definition.Behavior)
            {
                case NpcBehavior.Aggressive:
                    PlanAggressive(world, handle, collision, definition, position, desiredFocus, steps);
                    break;

                case NpcBehavior.Flee:
                    PlanFlee(world, handle, collision, position, desiredFocus, steps, ref random);
                    break;

                case NpcBehavior.Wander:
                    PlanWander(world, handle, collision, position, steps, ref random);
                    break;

                default:
                    break;
            }
        }
    }

    /// <summary>Resolves the entity the NPC currently focuses, if any.</summary>
    private static EntityHandle ResolveFocus(World world, EntityHandle handle)
    {
        if (!world.Has<Aggro>(handle))
        {
            return EntityHandle.None;
        }

        var aggro = world.Read<Aggro>(handle);
        if (!aggro.HasTarget
            || !world.Entities.IsAlive(aggro.Target)
            || (world.Has<VitalsComponent>(aggro.Target) && world.Read<VitalsComponent>(aggro.Target).IsDead)
            || (world.Has<ZoneTransfer>(aggro.Target) && world.Read<ZoneTransfer>(aggro.Target).HasTarget))
        {
            return EntityHandle.None;
        }

        return aggro.Target;
    }

    /// <summary>Pursues a focus target by planning to one of its free cardinal neighbours.</summary>
    private void PlanAggressive(
        World world,
        EntityHandle handle,
        MapCatalogCollision collision,
        NpcDefinition definition,
        in Position position,
        EntityHandle focus,
        Span<Direction> steps)
    {
        if (focus.IsNone || !world.Has<Position>(focus))
        {
            ClearPath(world, handle);
            return;
        }

        var targetPosition = world.Read<Position>(focus);
        if (targetPosition.Map != position.Map)
        {
            ClearPath(world, handle);
            return;
        }

        if (ChebyshevDistance(position.Tile, targetPosition.Tile) <= 1)
        {
            ClearPath(world, handle);
            return;
        }

        for (var index = 0; index < CardinalOrder.Length; index++)
        {
            var delta = CardinalOrder[index].Delta();
            var goal = new TilePosition(targetPosition.Tile.X + delta.X, targetPosition.Tile.Y + delta.Y);

            if (goal == position.Tile)
            {
                ClearPath(world, handle);
                return;
            }

            if (collision.IsBlocked(position.Map, goal, handle))
            {
                continue;
            }

            if (NpcPathPlanner.TryPlan(
                collision,
                position.Map,
                position.Tile,
                goal,
                handle,
                steps,
                out var length,
                out var reason))
            {
                WritePath(world, handle, steps[..length]);
                return;
            }

            TraceFailure(handle, definition.Id, reason);
        }

        ClearPath(world, handle);
    }

    /// <summary>Retreats from the focus target, preferring the dominant axis away from it.</summary>
    private void PlanFlee(
        World world,
        EntityHandle handle,
        MapCatalogCollision collision,
        in Position position,
        EntityHandle focus,
        Span<Direction> steps,
        ref DeterministicRandom random)
    {
        if (focus.IsNone || !world.Has<Position>(focus))
        {
            ClearPath(world, handle);
            return;
        }

        var targetPosition = world.Read<Position>(focus);
        if (targetPosition.Map != position.Map)
        {
            ClearPath(world, handle);
            return;
        }

        var dx = (long)position.Tile.X - targetPosition.Tile.X;
        var dy = (long)position.Tile.Y - targetPosition.Tile.Y;

        var horizontal = dx > 0 ? Direction.Right : Direction.Left;
        var vertical = dy > 0 ? Direction.Down : Direction.Up;

        if (dx == 0 && dy == 0)
        {
            var chosen = (Direction)(1 + random.NextInt32(4));
            TryRetreat(world, handle, collision, position, chosen, steps);
            return;
        }

        var primary = Math.Abs(dx) >= Math.Abs(dy) ? horizontal : vertical;
        var secondary = primary == horizontal ? vertical : horizontal;

        if (TryRetreat(world, handle, collision, position, primary, steps)
            || TryRetreat(world, handle, collision, position, secondary, steps))
        {
            return;
        }

        ClearPath(world, handle);
    }

    /// <summary>Plans a retreat along one axis, shortening the distance until a route exists.</summary>
    private static bool TryRetreat(
        World world,
        EntityHandle handle,
        MapCatalogCollision collision,
        in Position position,
        Direction direction,
        Span<Direction> steps)
    {
        var delta = direction.Delta();

        for (var distance = FleeDistanceTiles; distance >= 1; distance--)
        {
            var goal = new TilePosition(
                position.Tile.X + (delta.X * distance),
                position.Tile.Y + (delta.Y * distance));

            if (NpcPathPlanner.TryPlan(
                collision,
                position.Map,
                position.Tile,
                goal,
                handle,
                steps,
                out var length,
                out _))
            {
                WritePath(world, handle, steps[..length]);
                return true;
            }
        }

        return false;
    }

    /// <summary>Wanders to one random cardinally aligned tile inside the wander radius.</summary>
    private static void PlanWander(
        World world,
        EntityHandle handle,
        MapCatalogCollision collision,
        in Position position,
        Span<Direction> steps,
        ref DeterministicRandom random)
    {
        var direction = (Direction)(1 + random.NextInt32(4));
        var distance = 1 + random.NextInt32(WanderRadiusTiles);
        var delta = direction.Delta();
        var goal = new TilePosition(
            position.Tile.X + (delta.X * distance),
            position.Tile.Y + (delta.Y * distance));

        if (!NpcPathPlanner.TryPlan(
            collision,
            position.Map,
            position.Tile,
            goal,
            handle,
            steps,
            out var length,
            out var reason))
        {
            TraceFailure(handle, default, reason);
            ClearPath(world, handle);
            return;
        }

        WritePath(world, handle, steps[..length]);
    }

    /// <summary>Writes a planned route, or clears the path when the plan is empty.</summary>
    private static void WritePath(World world, EntityHandle handle, ReadOnlySpan<Direction> steps)
    {
        if (steps.IsEmpty)
        {
            ClearPath(world, handle);
            return;
        }

        var path = world.Read<PathFollow>(handle);
        var updated = path.WithPath(steps);
        if (updated.Equals(path))
        {
            return;
        }

        using var write = world.Write<PathFollow>(handle);
        write.Value = updated;
    }

    /// <summary>Clears the queued route; an already empty path is left untouched.</summary>
    private static void ClearPath(World world, EntityHandle handle)
    {
        if (!world.Has<PathFollow>(handle))
        {
            return;
        }

        var path = world.Read<PathFollow>(handle);
        if (path.Length == 0 && path.Index == 0)
        {
            return;
        }

        using var write = world.Write<PathFollow>(handle);
        write.Value = PathFollow.Empty;
    }

    /// <summary>Records why the brain could not plan a route.</summary>
    /// <remarks>
    /// The trace is a diagnostic, not authoritative state: it never influences a decision and a replay
    /// reproduces the same route without it.
    /// </remarks>
    private static void TraceFailure(EntityHandle handle, ContentId<NpcDefinition> definition, object reason) =>
        Trace.TraceWarning(
            FormattableString.Invariant(
                $"NPC {handle} ({definition.Value}) could not plan a path: {reason}."));

    /// <summary>Gets the collision view for the pinned content snapshot, rebuilding it only when inputs change.</summary>
    private MapCatalogCollision GetCollision(in SystemContext context)
    {
        if (_collision is null
            || !ReferenceEquals(_collisionContent, context.Content)
            || !ReferenceEquals(_collisionSpatial, context.Spatial))
        {
            _collisionContent = context.Content;
            _collisionSpatial = context.Spatial;
            _collision = new MapCatalogCollision(
                context.Content.Maps,
                new SpatialTileOccupancy(context.Spatial));
        }

        return _collision;
    }

    /// <summary>Computes the Chebyshev tile distance without overflowing.</summary>
    private static long ChebyshevDistance(TilePosition left, TilePosition right)
    {
        var dx = Math.Abs((long)left.X - right.X);
        var dy = Math.Abs((long)left.Y - right.Y);
        return Math.Max(dx, dy);
    }
}
