using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Movement.Collision;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.Common;
using MovementComponent = CryBits.Simulation.Contracts.Components.Movement;

namespace CryBits.Simulation.Systems.Ai;

/// <summary>
/// Validates the queued NPC route against the current collision state before a tick moves it.
/// </summary>
/// <remarks>
/// <para>
/// The brain plans a route once; the world can change before the route finishes (another entity steps onto
/// the next tile, content changes, or the plan was truncated at <see cref="PathFollow.Capacity"/>). The
/// check is anchored on the tile the entity will occupy: while a step is in flight the queued step starts
/// from <see cref="CryBits.Simulation.Contracts.Components.Movement.Destination"/>, not from the origin
/// tile, so a turn beside a wall is caught before it commits. This system runs in
/// <see cref="SystemPhase.PreSimulation"/> and clears a path whose next step has become statically blocked
/// or dynamically occupied, recording a trace diagnostic. Movement then sees an empty path and the brain
/// replans in the same tick.
/// </para>
/// <para>
/// The system writes only <see cref="PathFollow"/> and never extends a path: planning is the brain's
/// responsibility, and the cap is enforced by <see cref="NpcPathPlanner"/>. It reads no randomness, no
/// clock, and no process state. Clearing a route is an internal state correction, so it emits no
/// <see cref="CryBits.Simulation.Contracts.Events.CommandRejectedEvent"/>: there is no client sequence to
/// attribute it to, and a synthetic <c>Sequence = 0</c> fact would be indistinguishable from the W4-G
/// internal movement rejections on the wire. The trace diagnostic is the audit path.
/// </para>
/// </remarks>
[System(
    Phase = SystemPhase.PreSimulation,
    Reads = [typeof(Position), typeof(PathFollow), typeof(MovementComponent)],
    Writes = [typeof(PathFollow)],
    Cadence = 1)]
public sealed class NpcPathSystem : ISystem
{
    private MapCatalogCollision? _collision;
    private ContentSnapshot? _collisionContent;
    private ZoneSpatialIndex? _collisionSpatial;

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        var collision = GetCollision(context);

        foreach (var handle in world.Query<Position, PathFollow, MovementComponent>())
        {
            var path = world.Read<PathFollow>(handle);
            if (path.IsComplete)
            {
                continue;
            }

            var position = world.Read<Position>(handle);
            var movement = world.Read<MovementComponent>(handle);
            var origin = movement.Moving ? movement.Destination : position.Tile;
            var direction = path.GetStep(path.Index);
            var destination = Step(origin, direction);

            if (collision.IsBlocked(position.Map, destination, handle))
            {
                NpcDiagnostics.BlockedStep(handle, position.Map, origin, direction);

                using var write = world.Write<PathFollow>(handle);
                write.Value = PathFollow.Empty;
            }
        }
    }

    /// <summary>Steps one tile in a cardinal direction without overflowing.</summary>
    private static TilePosition Step(TilePosition tile, Direction direction)
    {
        var delta = direction.Delta();
        var x = (long)tile.X + delta.X;
        var y = (long)tile.Y + delta.Y;

        if (x is < int.MinValue or > int.MaxValue || y is < int.MinValue or > int.MaxValue)
        {
            return tile;
        }

        return new TilePosition((int)x, (int)y);
    }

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
}
