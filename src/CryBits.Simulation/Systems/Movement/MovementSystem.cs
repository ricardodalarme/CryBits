using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Commands;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Contracts.Events;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Movement.Collision;
using CryBits.Simulation.Movement.Steps;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.Common;
using MovementComponent = CryBits.Simulation.Contracts.Components.Movement;
using VitalsComponent = CryBits.Simulation.Contracts.Components.Vitals;

namespace CryBits.Simulation.Systems.Movement;

/// <summary>
/// The authoritative tile-movement system of a zone.
/// </summary>
/// <remarks>
/// <para>
/// The system consumes <see cref="MoveCommand"/> requests in buffer order (ingress supplies them sorted
/// by session and sequence) and advances every in-flight step by exactly one tick. A step is committed
/// with the map-aware <see cref="MovementKernel.Advance(IMapCollision?, in Position, in MovementComponent, in CryBits.Content.Rules.MovementRules)"/>
/// overload, so an arrival on a warp tile is reported as a fact; the map transfer itself is owned by
/// W4-J and the system deliberately leaves <see cref="Position.Map"/> unchanged.
/// </para>
/// <para>
/// Static collision comes from the pinned content snapshot and dynamic occupancy from the zone
/// <see cref="ZoneSpatialIndex"/>. Because the kernel validates only when a step starts, the system
/// additionally keeps a <see cref="DestinationClaims"/> table: two movers can never claim one
/// destination, and the claim is revalidated on the completing tick before the arrival is committed.
/// A conflict pauses the mover at its origin tile and reports a rejection instead of stacking two
/// entities on one tile.
/// </para>
/// <para>
/// The system is tick-based and integer-only. It reads no wall clock, draws no randomness, and makes
/// no allocation after the collision view and the claim scratch buffer are warm.
/// </para>
/// </remarks>
[System(
    Phase = SystemPhase.Simulation,
    Reads = [typeof(Position), typeof(MovementComponent), typeof(PathFollow), typeof(VitalsComponent)],
    Writes = [typeof(Position), typeof(MovementComponent), typeof(PathFollow)],
    Cadence = 1)]
public sealed class MovementSystem : ISystem
{
    private readonly DestinationClaims _claims = new();
    private readonly List<EntityHandle> _claimScratch = [];

    private MapCatalogCollision? _collision;
    private ContentSnapshot? _collisionContent;
    private ZoneSpatialIndex? _collisionSpatial;

    /// <summary>Gets the number of destination claims currently held.</summary>
    /// <remarks>
    /// Exposed for diagnostics and tests; the value is an implementation detail of the tick, not
    /// authoritative world state.
    /// </remarks>
    public int DestinationClaimCount => _claims.Count;

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;

        PruneClaims(context, world);
        AdvanceMovers(context, world);
        ApplyMoveCommands(context, world);
        ApplyPathFollow(context, world);
    }

    /// <summary>Drops claims whose owner is gone, idle, or no longer moving towards the claimed tile.</summary>
    private void PruneClaims(in SystemContext context, World world)
    {
        _claims.CopyOwners(_claimScratch);

        for (var i = 0; i < _claimScratch.Count; i++)
        {
            var owner = _claimScratch[i];

            if (!world.Entities.IsAlive(owner)
                || !world.Has<Position>(owner)
                || !world.Has<MovementComponent>(owner))
            {
                _claims.Release(owner);
                continue;
            }

            var movement = world.Read<MovementComponent>(owner);
            if (!movement.Moving
                || !_claims.TryGetClaim(owner, out var map, out var tile)
                || map != world.Read<Position>(owner).Map
                || tile != movement.Destination)
            {
                _claims.Release(owner);
            }
        }
    }

    /// <summary>Integrates every in-flight step by one tick and commits arrivals.</summary>
    private void AdvanceMovers(in SystemContext context, World world)
    {
        var rules = context.Content.Rules.Movement;
        var collision = GetCollision(context);

        foreach (var handle in world.Query<Position, MovementComponent>())
        {
            var position = world.Read<Position>(handle);
            var movement = world.Read<MovementComponent>(handle);

            if (!movement.Moving)
            {
                continue;
            }

            var result = MovementKernel.Advance(collision, position, movement, rules);

            if (!result.Arrived)
            {
                WritePosition(world, handle, result.Position);
                continue;
            }

            var origin = position.Tile;
            var destination = movement.Destination;
            var contested = _claims.IsClaimedByOther(position.Map, destination, handle);

            if (!contested)
            {
                var occupant = context.Spatial.FindBlockingEntity(position.Map, destination);
                contested = occupant.HasValue && occupant.Value != handle;
            }

            _claims.Release(handle);

            if (contested)
            {
                PauseAtOrigin(context, world, handle, position, movement);
                continue;
            }

            WritePosition(world, handle, result.Position);
            WriteMovement(world, handle, result.Movement);
            SpatialIndexSync.Reconcile(world, context.Spatial, handle, position, result.Position);

            EmitMoved(context, handle, origin, result.Position);

            if (result.Warp && result.WarpTarget is { } warp)
            {
                EmitWarped(context, handle, position.Map, warp.Map, warp.Position);
            }
        }
    }

    /// <summary>Consumes the pending <see cref="MoveCommand"/> requests in sequence order.</summary>
    private void ApplyMoveCommands(in SystemContext context, World world)
    {
        var commands = context.Commands;
        if (commands is null)
        {
            return;
        }

        var pending = commands.Get<MoveCommand>();
        for (var i = 0; i < pending.Length; i++)
        {
            var command = pending[i];

            if (!world.Entities.IsAlive(command.Actor))
            {
                EmitRejection(context, command.Actor, command.Sequence, CommandRejectionReason.UnknownTarget);
                continue;
            }

            if (!world.Has<Position>(command.Actor) || !world.Has<MovementComponent>(command.Actor))
            {
                EmitRejection(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
                continue;
            }

            if (IsDead(world, command.Actor))
            {
                EmitRejection(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
                continue;
            }

            var position = world.Read<Position>(command.Actor);
            var movement = world.Read<MovementComponent>(command.Actor);

            if (!TryStartStep(
                context,
                command.Actor,
                position,
                movement,
                command.Direction,
                command.Mode,
                out var reason))
            {
                EmitRejection(context, command.Actor, command.Sequence, reason);
            }
        }
    }

    /// <summary>Starts at most one path step per idle entity and clears a path whose next step is blocked.</summary>
    private void ApplyPathFollow(in SystemContext context, World world)
    {
        foreach (var handle in world.Query<Position, MovementComponent, PathFollow>())
        {
            var path = world.Read<PathFollow>(handle);
            if (path.IsComplete)
            {
                continue;
            }

            var movement = world.Read<MovementComponent>(handle);
            if (movement.Moving)
            {
                continue;
            }

            var position = world.Read<Position>(handle);
            var direction = path.GetStep(path.Index);

            if (!TryStartStep(context, handle, position, movement, direction, movement.Mode, out var reason))
            {
                WritePath(world, handle, PathFollow.Empty);
                EmitRejection(context, handle, 0, reason);
                continue;
            }

            WritePath(world, handle, path.Advance());
        }
    }

    /// <summary>Determines whether an entity carries vitals and has no hit points left.</summary>
    private static bool IsDead(World world, EntityHandle handle) =>
        world.Has<VitalsComponent>(handle) && world.Read<VitalsComponent>(handle).Hp <= 0;

    /// <summary>Claims a destination and asks the kernel to start one tile step.</summary>
    private bool TryStartStep(
        in SystemContext context,
        EntityHandle handle,
        in Position position,
        in MovementComponent movement,
        Direction direction,
        MovementMode mode,
        out CommandRejectionReason reason)
    {
        reason = CommandRejectionReason.InvalidState;

        if (!direction.IsCardinal())
        {
            reason = CommandRejectionReason.OutOfRange;
            return false;
        }

        if (movement.Moving && movement.Direction != direction)
        {
            return false;
        }

        var delta = direction.Delta();
        var x = (long)position.Tile.X + delta.X;
        var y = (long)position.Tile.Y + delta.Y;

        if (x is < int.MinValue or > int.MaxValue || y is < int.MinValue or > int.MaxValue)
        {
            reason = CommandRejectionReason.OutOfRange;
            return false;
        }

        var destination = new TilePosition((int)x, (int)y);

        if (!_claims.TryClaim(position.Map, destination, handle))
        {
            return false;
        }

        var result = MovementKernel.Start(
            position,
            movement,
            direction,
            mode,
            GetCollision(context),
            context.Content.Rules.Movement);

        if (!result.Started)
        {
            if (!movement.Moving)
            {
                _claims.Release(handle);
            }

            reason = MapFailure(result.Reason);
            return false;
        }

        if (!result.Movement.Equals(movement))
        {
            WriteMovement(context.World, handle, result.Movement);
        }

        return true;
    }

    /// <summary>Stops a mover on its origin tile when its destination was taken in the meantime.</summary>
    private static void PauseAtOrigin(
        in SystemContext context,
        World world,
        EntityHandle handle,
        in Position position,
        in MovementComponent movement)
    {
        var center = MovementKernel.TileCenter(position.Tile);

        WritePosition(world, handle, position with { World = center });
        WriteMovement(
            world,
            handle,
            movement with
            {
                Target = center,
                Destination = position.Tile,
                Moving = false,
            });

        EmitRejection(context, handle, 0, CommandRejectionReason.InvalidState);
    }

    /// <summary>Gets the collision view for the pinned content snapshot, rebuilding it only when the inputs change.</summary>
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

    /// <summary>Writes a position through the scoped write API.</summary>
    private static void WritePosition(World world, EntityHandle handle, in Position position)
    {
        using var write = world.Write<Position>(handle);
        write.Value = position;
    }

    /// <summary>Writes a movement component through the scoped write API.</summary>
    private static void WriteMovement(World world, EntityHandle handle, MovementComponent movement)
    {
        using var write = world.Write<MovementComponent>(handle);
        write.Value = movement;
    }

    /// <summary>Writes a path component through the scoped write API.</summary>
    private static void WritePath(World world, EntityHandle handle, PathFollow path)
    {
        using var write = world.Write<PathFollow>(handle);
        write.Value = path;
    }

    /// <summary>Emits an arrival fact when the zone has an event buffer.</summary>
    private static void EmitMoved(
        in SystemContext context,
        EntityHandle handle,
        TilePosition from,
        in Position position)
    {
        var events = context.Events;
        if (events is null)
        {
            return;
        }

        events.Emit(
            new EntityMovedEvent(
                handle,
                from,
                position.Tile,
                position.World,
                position.Facing,
                context.Tick.Tick));
    }

    /// <summary>Emits a warp fact when the arrival tile names a warp target.</summary>
    private static void EmitWarped(
        in SystemContext context,
        EntityHandle handle,
        MapId fromMap,
        MapId toMap,
        TilePosition position)
    {
        var events = context.Events;
        if (events is null)
        {
            return;
        }

        events.Emit(new EntityWarpedEvent(handle, fromMap, toMap, position, context.Tick.Tick));
    }

    /// <summary>Emits a rejection fact when the zone has an event buffer.</summary>
    private static void EmitRejection(
        in SystemContext context,
        EntityHandle actor,
        uint sequence,
        CommandRejectionReason reason)
    {
        var events = context.Events;
        if (events is null)
        {
            return;
        }

        events.Emit(new CommandRejectedEvent(actor, sequence, reason, context.Tick.Tick));
    }

    /// <summary>Maps a kernel start failure to the client-facing rejection reason.</summary>
    private static CommandRejectionReason MapFailure(MovementStartFailure failure) => failure switch
    {
        MovementStartFailure.OutOfBounds => CommandRejectionReason.OutOfRange,
        MovementStartFailure.NotCardinal => CommandRejectionReason.OutOfRange,
        _ => CommandRejectionReason.InvalidState,
    };
}
