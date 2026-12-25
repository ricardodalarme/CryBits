using CryBits.Content.Catalogs;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using CryBits.Contracts.Events;
using CryBits.Simulation.Conditions;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Ecs;
using CryBits.Contracts.Movement.Collision;
using CryBits.Contracts.Movement.Free;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.Events;
using CryBits.Simulation.Systems.Common;
using CryBits.Simulation.Systems.Statuses;
using CryBits.Simulation.Variables;
using MovementComponent = CryBits.Contracts.Components.Movement;
using VitalsComponent = CryBits.Contracts.Components.Vitals;

namespace CryBits.Simulation.Systems.Movement;

/// <summary>
/// Moves every character freely between the walls of its map.
/// </summary>
/// <remarks>
/// <para>
/// Players follow <see cref="MoveCommand"/> inputs, one per tick. A late input is covered by repeating
/// the last one for <see cref="MaxCoastTicks"/> ticks, then the character stands. Server-driven
/// entities walk toward their <see cref="PathFollow.Waypoint"/> with the same kernel.
/// </para>
/// <para>Characters do not block each other.</para>
/// <para>
/// A player whose centre enters a warp tile is placed on its target at once. Only warps between maps of
/// one zone are followed.
/// </para>
/// </remarks>
[System(
    Phase = SystemPhase.Simulation,
    Reads = [typeof(Position), typeof(MovementComponent), typeof(PathFollow), typeof(VitalsComponent), typeof(NpcState), typeof(PlayerProfile), typeof(ActiveStatuses), typeof(EventViews)],
    Writes = [typeof(Position), typeof(MovementComponent), typeof(PathFollow), typeof(ZoneTransfer), typeof(ActiveStatuses)],
    Cadence = 1)]
public sealed class MovementSystem : ISystem
{
    /// <summary>How many ticks the last input is repeated when none arrives.</summary>
    public const int MaxCoastTicks = 4;

    private readonly HashSet<EntityHandle> _fed = [];
    private readonly EventWalls _eventWalls = new();

    private readonly VariableStore? _variables;
    private readonly IPartyQuery? _parties;
    private readonly EventStage? _stage;
    private MapCatalogCollision? _collision;
    private ContentSnapshot? _collisionContent;

    /// <summary>Initializes the movement system.</summary>
    /// <param name="variables">Optional variable store for warp condition checks.</param>
    /// <param name="parties">Optional party query for warp condition checks.</param>
    /// <param name="stage">Who events are walking.</param>
    public MovementSystem(VariableStore? variables = null, IPartyQuery? parties = null, EventStage? stage = null)
    {
        _stage = stage;
        _variables = variables;
        _parties = parties;
    }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        if (!ReferenceEquals(_collisionContent, context.Content))
        {
            _collisionContent = context.Content;
            _collision = new MapCatalogCollision(context.Content.Maps);
        }

        _fed.Clear();
        PromoteWaitingInputs(world);
        ApplyMoveCommands(context, world);

        foreach (var handle in world.Query<Position, MovementComponent>())
        {
            var movement = world.Read<MovementComponent>(handle);
            if ((world.Has<VitalsComponent>(handle) && world.Read<VitalsComponent>(handle).IsDead)
                || StatusRules.HasRestriction(context.Content, world, handle, CryBits.Content.Definitions.StatusRestriction.CannotMove))
            {
                // Whoever falls or is held fast is no longer part of a scene.
                if (world.Has<VitalsComponent>(handle) && world.Read<VitalsComponent>(handle).IsDead)
                {
                    _stage?.Stop(handle);
                }

                Stop(world, handle, movement);
            }
            else if (TryGetScene(world, handle, out var scene))
            {
                WalkScene(context, world, handle, movement, scene);
            }
            else if (world.Has<EventViews>(handle) && world.Read<EventViews>(handle).Prompt.IsOpen)
            {
                Stop(world, handle, movement);
            }
            else if (world.Has<PathFollow>(handle) && world.Has<NpcState>(handle))
            {
                WalkPath(context, world, handle, movement);
            }
            else
            {
                WalkInput(context, world, handle, movement);
            }
        }
    }

    private void PromoteWaitingInputs(World world)
    {
        foreach (var handle in world.Query<Position, MovementComponent>())
        {
            var movement = world.Read<MovementComponent>(handle);
            if (movement.NextSequence == 0)
            {
                continue;
            }

            _fed.Add(handle);
            WriteMovement(world, handle, movement with
            {
                Heading = movement.NextHeading,
                Mode = movement.NextMode,
                Sequence = movement.NextSequence,
                NextHeading = 0,
                NextMode = MovementMode.Walk,
                NextSequence = 0,
                CoastTicks = 0,
            });
        }
    }

    private void ApplyMoveCommands(in SystemContext context, World world)
    {
        if (context.Commands is null)
        {
            return;
        }

        var pending = context.Commands.Get<MoveCommand>();
        for (var i = 0; i < pending.Length; i++)
        {
            var command = pending[i];
            var actor = command.Actor;

            if (!world.Entities.IsAlive(actor))
            {
                Reject(context, actor, command.Sequence, CommandRejectionReason.UnknownTarget);
                continue;
            }

            if (!world.Has<Position>(actor) || !world.Has<MovementComponent>(actor))
            {
                Reject(context, actor, command.Sequence, CommandRejectionReason.InvalidState);
                continue;
            }

            // A client sends an input every tick, also while its character lies dead. Refusing each one would
            // flood the player with errors, so it is taken as standing still.
            var dead = world.Has<VitalsComponent>(actor) && world.Read<VitalsComponent>(actor).IsDead;
            var heading = dead ? default : command.Heading;
            var movement = world.Read<MovementComponent>(actor);
            WriteMovement(world, actor, _fed.Add(actor)
                ? movement with { Heading = heading, Mode = command.Mode, Sequence = command.Sequence, CoastTicks = 0 }
                : movement with { NextHeading = heading, NextMode = command.Mode, NextSequence = command.Sequence });
        }
    }

    private void WalkInput(in SystemContext context, World world, EntityHandle handle, MovementComponent movement)
    {
        if (!_fed.Contains(handle) && movement.Heading != 0)
        {
            movement = movement.CoastTicks >= MaxCoastTicks
                ? movement with { Heading = 0, CoastTicks = 0 }
                : movement with { CoastTicks = (byte)(movement.CoastTicks + 1) };
        }

        if (movement.Heading == 0)
        {
            WriteMovement(world, handle, movement with { Moving = false });
            return;
        }

        var rules = context.Content.Rules.Movement;
        var baseSpeed = movement.Mode == MovementMode.Run ? rules.RunUnitsPerTick : rules.WalkUnitsPerTick;
        var speed = StatusRules.ScaleMoveSpeed(context.Content, world, handle, baseSpeed);
        var heading = new Heading(movement.Heading);
        var moved = Step(context, world, handle, heading, speed);
        if (moved)
        {
            var commands = context.Commands;
            StatusRules.ClearByTrigger(
                context.Content,
                world,
                context.Tick.Tick,
                handle,
                CryBits.Content.Definitions.StatusEndTrigger.Move,
                commands is not null ? req => commands.Add(req) : null,
                context.Events);
        }

        WriteMovement(world, handle, movement with { SpeedUnitsPerTick = speed, Moving = moved });
    }

    private void WalkPath(in SystemContext context, World world, EntityHandle handle, MovementComponent movement)
    {
        var path = world.Read<PathFollow>(handle);
        if (!path.Active || movement.SpeedUnitsPerTick <= 0)
        {
            Stop(world, handle, movement);
            return;
        }

        var from = world.Read<Position>(handle).World;
        var x = path.Waypoint.X - from.X;
        var y = path.Waypoint.Y - from.Y;
        var distance = IntegerMath.Sqrt(((long)x * x) + ((long)y * y));
        var baseSpeed = Math.Min(movement.SpeedUnitsPerTick, FreeMovementKernel.MaxSpeed);
        var scaledSpeed = StatusRules.ScaleMoveSpeed(context.Content, world, handle, baseSpeed);
        var speed = (int)Math.Min(distance, scaledSpeed);
        var heading = Heading.FromVector(x, y);
        var moved = speed > 0 && Step(context, world, handle, heading, speed);

        // Arriving, and being stopped by a wall, both end the walk; the planner picks the next point.
        if (!moved || distance <= speed)
        {
            using var write = world.Write<PathFollow>(handle);
            write.Value = PathFollow.Empty;
        }

        WriteMovement(world, handle, movement with { Heading = moved ? heading.Value : (byte)0, Moving = moved });
    }

    private bool TryGetScene(World world, EntityHandle handle, out SceneWalk walk)
    {
        walk = default;
        if (_stage is null || !_stage.TryGetWalk(handle, out walk))
        {
            return false;
        }

        // A fight matters more than a scene, and a walk ends where its map does.
        if ((world.Has<NpcState>(handle) && world.Read<NpcState>(handle).Target != EntityHandle.None)
            || world.Read<Position>(handle).Map != walk.Map)
        {
            _stage.Stop(handle);
            return false;
        }

        return true;
    }

    private void WalkScene(
        in SystemContext context, World world, EntityHandle handle, MovementComponent movement, in SceneWalk scene)
    {
        var from = world.Read<Position>(handle).World;
        var x = scene.Target.X - from.X;
        var y = scene.Target.Y - from.Y;
        var distance = IntegerMath.Sqrt(((long)x * x) + ((long)y * y));
        var walk = Math.Min(context.Content.Rules.Movement.WalkUnitsPerTick, FreeMovementKernel.MaxSpeed);
        var speed = (int)Math.Min(distance, StatusRules.ScaleMoveSpeed(context.Content, world, handle, walk));
        if (scene.Arrived || speed <= 0)
        {
            _stage!.Arrive(handle, keep: world.Has<NpcState>(handle), reached: from == scene.Target);
            Stop(world, handle, movement);
            return;
        }

        var heading = Heading.FromVector(x, y);
        var moved = Step(context, world, handle, heading, speed);
        var arrived = !moved || distance <= speed;
        if (arrived)
        {
            _stage!.Arrive(
                handle, keep: world.Has<NpcState>(handle), reached: world.Read<Position>(handle).World == scene.Target);
        }

        // Ending with no heading keeps a player from coasting on after the scene.
        WriteMovement(world, handle, movement with
        {
            Heading = arrived ? (byte)0 : heading.Value,
            Moving = moved,
            NextHeading = 0,
            NextSequence = 0,
            CoastTicks = 0,
        });
    }

    private static void Stop(World world, EntityHandle handle, MovementComponent movement) =>
        WriteMovement(world, handle, movement with
        {
            Heading = 0,
            Moving = false,
            NextHeading = 0,
            NextSequence = 0,
            CoastTicks = 0,
        });

    private bool Step(in SystemContext context, World world, EntityHandle handle, Heading heading, int speed)
    {
        var position = world.Read<Position>(handle);
        IWallGrid walls = new MapWalls(_collision!, position.Map);
        if (world.Has<EventViews>(handle))
        {
            walls = _eventWalls.Set(new MapWalls(_collision!, position.Map), context.Content, world.Read<EventViews>(handle));
        }

        var result = FreeMovementKernel.Move(
            walls,
            position.World,
            CharacterBody.Box,
            heading,
            speed,
            CharacterBody.CornerNudge);

        var facing = StatusRules.HasRestriction(context.Content, world, handle, CryBits.Content.Definitions.StatusRestriction.CannotTurn)
            ? Direction.None
            : heading.Facing;
        var next = position with { World = result.Position, Facing = facing == Direction.None ? position.Facing : facing };
        if (next == position)
        {
            return false;
        }

        using (var write = world.Write<Position>(handle))
        {
            write.Value = next;
        }

        SpatialIndexSync.Reconcile(world, context.Spatial, handle, position, next);

        if (next.World == position.World)
        {
            return false;
        }

        if (next.Tile != position.Tile && world.Has<PlayerProfile>(handle))
        {
            FollowWarp(context, world, handle, next);
        }

        context.Events?.Emit(new EntityMovedEvent(
            handle,
            position.Tile,
            next.Tile,
            next.World,
            next.Facing,
            context.Tick.Tick));
        return true;
    }

    private void FollowWarp(in SystemContext context, World world, EntityHandle handle, in Position from)
    {
        if (!context.Content.Maps.TryGet(from.Map, out var source))
        {
            return;
        }

        foreach (var warp in source.Definition.Warps)
        {
            if (warp.From != from.Tile
                || !context.Content.Maps.TryGet(warp.Target.Map, out var target))
            {
                continue;
            }

            if (!warp.Conditions.IsDefaultOrEmpty)
            {
                var condCtx = new ConditionContext(
                    world,
                    context.Content,
                    handle,
                    variables: _variables,
                    parties: _parties,
                    random: ConditionRandom.For(context, handle, 0));
                if (!ConditionEvaluator.EvaluateAll(in condCtx, warp.Conditions).Passed)
                {
                    continue;
                }
            }

            if (!source.Definition.SharesZoneWith(target.Definition))
            {
                // Another zone owns that map: the host moves the character between ticks.
                if (world.Has<ZoneTransfer>(handle))
                {
                    using var transfer = world.Write<ZoneTransfer>(handle);
                    transfer.Value = new ZoneTransfer(
                        target.Definition.Zone,
                        warp.Target.Map,
                        warp.Target.Position,
                        TransferState.Requested);
                }

                return;
            }

            var to = new Position(warp.Target.Map, warp.Target.Position.ToWorldCenter(), warp.Target.Facing);
            using (var write = world.Write<Position>(handle))
            {
                write.Value = to;
            }

            SpatialIndexSync.Reconcile(world, context.Spatial, handle, from, to);
            context.Events?.Emit(new EntityWarpedEvent(handle, from.Map, to.Map, to.Tile, context.Tick.Tick));
            ImpactCues.Appeared(context, world, handle);
            return;
        }
    }

    /// <summary>Writes only a change, so an idle entity is not replicated every tick.</summary>
    private static void WriteMovement(World world, EntityHandle handle, MovementComponent movement)
    {
        if (world.Read<MovementComponent>(handle) == movement)
        {
            return;
        }

        using var write = world.Write<MovementComponent>(handle);
        write.Value = movement;
    }

    private static void Reject(in SystemContext context, EntityHandle actor, uint sequence, CommandRejectionReason reason) =>
        context.Events?.Emit(new CommandRejectedEvent(actor, sequence, reason, context.Tick.Tick));
}
