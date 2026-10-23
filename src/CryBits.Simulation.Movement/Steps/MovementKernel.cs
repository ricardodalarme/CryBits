using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;
using MovementComponent = CryBits.Simulation.Contracts.Components.Movement;
using CryBits.Simulation.Movement.Collision;

namespace CryBits.Simulation.Movement.Steps;

/// <summary>
/// The deterministic, integer-only kernel that moves an entity between adjacent tiles.
/// </summary>
/// <remarks>
/// <para>
/// The kernel is a pure function of its inputs: the same position, movement, rules, and collision
/// answer produce the same bytes on every host. It never reads a clock, a random generator, or a
/// hash code, and it never allocates.
/// </para>
/// <para>
/// A step is committed at <see cref="Start"/> and then integrated one tick at a time by
/// <c>Advance</c>. Tile centres are <c>tile * 1024 + 512</c>, so they are exact integers even
/// for negative tile coordinates. Movement is a straight interpolation towards the target centre on
/// each axis, clamped so the target is never overshot.
/// </para>
/// </remarks>
public static class MovementKernel
{
    /// <summary>Gets the exact world position at the centre of a tile.</summary>
    /// <param name="tile">The tile position.</param>
    /// <returns>The tile centre in world units.</returns>
    /// <exception cref="OverflowException">
    /// The centre is outside the <see cref="int"/> range.
    /// </exception>
    public static WorldPosition TileCenter(TilePosition tile) => tile.ToWorldCenter();

    /// <summary>Determines whether an actor on a tile can step in a direction.</summary>
    /// <param name="map">The collision view to query.</param>
    /// <param name="mapId">The map the actor is on.</param>
    /// <param name="from">The tile the actor occupies.</param>
    /// <param name="direction">The direction to test.</param>
    /// <returns>
    /// <see langword="true"/> when the direction is cardinal and the adjacent tile is in bounds and
    /// unblocked; otherwise <see langword="false"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="map"/> is <see langword="null"/>.</exception>
    public static bool CanStep(
        IMapCollision map,
        MapId mapId,
        TilePosition from,
        Direction direction)
    {
        ArgumentNullException.ThrowIfNull(map);

        if (!direction.IsCardinal())
        {
            return false;
        }

        if (!TryGetDestination(from, direction, out var destination))
        {
            return false;
        }

        return map.IsInBounds(mapId, destination)
            && !map.IsBlocked(mapId, destination);
    }

    /// <summary>Begins a step to the adjacent tile in a direction.</summary>
    /// <remarks>
    /// <para>
    /// A fresh step requires an idle actor, a cardinal direction, initialized rules with a positive
    /// speed for the requested mode, and an in-bounds unblocked destination. A rejected request
    /// returns the input position and movement unchanged.
    /// </para>
    /// <para>
    /// Starting the current direction again while moving is accepted as input buffering: the result
    /// reports success and returns the in-flight step untouched, so the progress already made is
    /// kept. The speed, mode, and facing of an in-flight step are not reset.
    /// </para>
    /// <para>
    /// The facing does not change here. It is committed by <c>Advance</c> on arrival, while
    /// the in-flight direction is available from <see cref="CryBits.Simulation.Contracts.Components.Movement.Direction"/>.
    /// </para>
    /// </remarks>
    /// <param name="position">The actor position.</param>
    /// <param name="movement">The actor movement state.</param>
    /// <param name="direction">The cardinal direction to step in.</param>
    /// <param name="mode">The pace of the step.</param>
    /// <param name="map">The collision view to query.</param>
    /// <param name="rules">The movement tunables that supply the speed.</param>
    /// <returns>The accepted in-flight step, or the unchanged state with a failure reason.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="map"/> is <see langword="null"/>.</exception>
    public static MovementStartResult Start(
        in Position position,
        in MovementComponent movement,
        Direction direction,
        MovementMode mode,
        IMapCollision map,
        in MovementRules rules)
    {
        ArgumentNullException.ThrowIfNull(map);

        if (!direction.IsCardinal())
        {
            return MovementStartResult.Rejected(
                MovementStartFailure.NotCardinal,
                position,
                movement);
        }

        if (movement.Moving)
        {
            return movement.Direction == direction
                ? new MovementStartResult(true, MovementStartFailure.None, position, movement)
                : MovementStartResult.Rejected(
                    MovementStartFailure.AlreadyMoving,
                    position,
                    movement);
        }

        var speed = mode switch
        {
            MovementMode.Walk => rules.WalkUnitsPerTick,
            MovementMode.Run => rules.RunUnitsPerTick,
            _ => 0,
        };

        if (speed <= 0)
        {
            return MovementStartResult.Rejected(
                MovementStartFailure.InvalidRules,
                position,
                movement);
        }

        if (!TryGetDestination(position.Tile, direction, out var destination))
        {
            return MovementStartResult.Rejected(
                MovementStartFailure.OutOfBounds,
                position,
                movement);
        }

        if (!map.IsInBounds(position.Map, destination))
        {
            return MovementStartResult.Rejected(
                MovementStartFailure.OutOfBounds,
                position,
                movement);
        }

        if (map.IsBlocked(position.Map, destination))
        {
            return MovementStartResult.Rejected(
                MovementStartFailure.Blocked,
                position,
                movement);
        }

        var step = new MovementComponent(
            TileCenter(destination),
            destination,
            direction,
            mode,
            speed,
            Moving: true);

        return new MovementStartResult(true, MovementStartFailure.None, position, step);
    }

    /// <summary>Advances an in-flight step by one tick without warp lookup.</summary>
    /// <param name="position">The actor position.</param>
    /// <param name="movement">The actor movement state.</param>
    /// <param name="rules">The movement tunables. Present for signature symmetry; the speed is
    /// already committed on <paramref name="movement"/>.</param>
    /// <returns>The stepped state. A warp is never reported by this overload.</returns>
    /// <remarks>
    /// This overload is the tick-local hot path. Callers that need warp detection use the
    /// warp-aware <c>Advance</c> overload that accepts <see cref="IMapCollision"/>.
    /// </remarks>
    public static MovementStepResult Advance(
        in Position position,
        in MovementComponent movement,
        in MovementRules rules)
    {
        _ = rules;
        return Advance(null, position, movement, rules);
    }

    /// <summary>Advances an in-flight step by one tick and detects a warp on arrival.</summary>
    /// <param name="map">
    /// The collision view used to resolve the warp on the arrival tile, or <see langword="null"/> to
    /// skip warp detection.
    /// </param>
    /// <param name="position">The actor position.</param>
    /// <param name="movement">The actor movement state.</param>
    /// <param name="rules">The movement tunables. Present for signature symmetry; the speed is
    /// already committed on <paramref name="movement"/>.</param>
    /// <returns>
    /// The stepped state. On the arrival tick <see cref="MovementStepResult.Arrived"/> is
    /// <see langword="true"/> and, when the arrival tile has a warp,
    /// <see cref="MovementStepResult.Warp"/> is <see langword="true"/> with its target.
    /// </returns>
    /// <remarks>
    /// <para>
    /// An idle actor is returned unchanged with <see cref="MovementStepResult.Arrived"/> and
    /// <see cref="MovementStepResult.Moving"/> both <see langword="false"/>.
    /// </para>
    /// <para>
    /// Each axis moves at most <see cref="CryBits.Simulation.Contracts.Components.Movement.SpeedUnitsPerTick"/> units towards the target. If
    /// the remaining distance is not greater than the speed the axis snaps to the target, so the step
    /// never overshoots and always lands exactly on the tile centre. The tile and facing are
    /// committed only on the arrival tick; while in transit the world position is authoritative and
    /// the tile still names the origin cell.
    /// </para>
    /// </remarks>
    public static MovementStepResult Advance(
        IMapCollision? map,
        in Position position,
        in MovementComponent movement,
        in MovementRules rules)
    {
        _ = rules;

        if (!movement.Moving)
        {
            return new MovementStepResult(false, false, false, position, movement, null);
        }

        var speed = movement.SpeedUnitsPerTick;
        var target = movement.Target;
        var travelledX = StepAxis(position.World.X, target.X, speed);
        var travelledY = StepAxis(position.World.Y, target.Y, speed);
        var world = new WorldPosition(travelledX, travelledY);

        if (travelledX != target.X || travelledY != target.Y)
        {
            var inFlight = position with { World = world };
            return new MovementStepResult(false, false, true, inFlight, movement, null);
        }

        var arrived = position with
        {
            Tile = movement.Destination,
            World = target,
            Facing = movement.Direction,
        };

        var idle = movement with { Moving = false };
        var warp = map?.GetWarp(arrived.Map, movement.Destination);

        return new MovementStepResult(
            Arrived: true,
            Warp: warp.HasValue,
            Moving: false,
            arrived,
            idle,
            warp);
    }

    /// <summary>Computes the adjacent tile in a cardinal direction without overflowing.</summary>
    /// <param name="from">The origin tile.</param>
    /// <param name="direction">The cardinal direction.</param>
    /// <param name="destination">The adjacent tile when it fits in the coordinate range.</param>
    /// <returns><see langword="true"/> when the destination is representable.</returns>
    private static bool TryGetDestination(
        TilePosition from,
        Direction direction,
        out TilePosition destination)
    {
        var delta = direction.Delta();
        var x = (long)from.X + delta.X;
        var y = (long)from.Y + delta.Y;

        if (x < int.MinValue || x > int.MaxValue || y < int.MinValue || y > int.MaxValue)
        {
            destination = from;
            return false;
        }

        destination = new TilePosition((int)x, (int)y);
        return true;
    }

    /// <summary>Moves one axis towards a target without overshooting.</summary>
    /// <param name="value">The current coordinate.</param>
    /// <param name="target">The target coordinate.</param>
    /// <param name="speed">The maximum distance to travel. Non-positive values snap to the target.</param>
    /// <returns>The new coordinate.</returns>
    private static int StepAxis(int value, int target, int speed)
    {
        var remaining = (long)target - value;
        if (remaining == 0)
        {
            return value;
        }

        if (speed <= 0 || (remaining < 0 ? -remaining : remaining) <= speed)
        {
            return target;
        }

        return remaining > 0 ? value + speed : value - speed;
    }
}
