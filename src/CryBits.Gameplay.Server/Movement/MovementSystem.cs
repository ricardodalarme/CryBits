using CryBits.Content.Catalogs;
using CryBits.Contracts.Common;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Collision;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Statuses;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Movement;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Movement;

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
    Name = "rpg.movement",
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(Position),
        typeof(MovementState),
        typeof(PathFollow),
        typeof(VitalPools),
        typeof(NpcState),
        typeof(PlayerProfile),
        typeof(ActiveStatuses),
        typeof(EventViews),
        typeof(Shared.Cutscenes.CutsceneWatch),
    ],
    Writes = [
        typeof(Position),
        typeof(MovementState),
        typeof(PathFollow),
        typeof(ZoneTransfer),
        typeof(ActiveStatuses),
    ],
    Cadence = 1
)]
public sealed class MovementSystem : ISystem
{
    /// <summary>How many ticks the last input is repeated when none arrives.</summary>
    public const int MaxCoastTicks = 4;

#pragma warning disable IDE0052 // Injected game day is not read; suspected wiring bug, kept for a separate ticket.
    private readonly IGameDay? _day;
#pragma warning restore IDE0052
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
    /// <param name="day">The game day, for conditions that read it.</param>
    public MovementSystem(
        VariableStore? variables = null,
        IPartyQuery? parties = null,
        EventStage? stage = null,
        IGameDay? day = null
    )
    {
        _day = day;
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

        foreach (var handle in world.Query<Position, MovementState>())
        {
            var movement = world.Read<MovementState>(handle);
            if (
                (world.Has<VitalPools>(handle) && world.Read<VitalPools>(handle).IsDead)
                || StatusRules.HasRestriction(
                    context.Content,
                    world,
                    handle,
                    Content.Definitions.StatusRestriction.CannotMove
                )
            )
            {
                // Whoever falls or is held fast is no longer part of a scene.
                if (world.Has<VitalPools>(handle) && world.Read<VitalPools>(handle).IsDead)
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
        foreach (var handle in world.Query<Position, MovementState>())
        {
            var movement = world.Read<MovementState>(handle);
            if (movement.NextSequence == 0)
            {
                continue;
            }

            _fed.Add(handle);
            WriteMovement(
                world,
                handle,
                movement with
                {
                    Heading = movement.NextHeading,
                    Mode = movement.NextMode,
                    Sequence = movement.NextSequence,
                    NextHeading = 0,
                    NextMode = MovementMode.Walk,
                    NextSequence = 0,
                    CoastTicks = 0,
                }
            );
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

            if (!world.Has<Position>(actor) || !world.Has<MovementState>(actor))
            {
                Reject(context, actor, command.Sequence, CommandRejectionReason.InvalidState);
                continue;
            }

            // A client sends an input every tick, also while its character lies dead. Refusing each one would
            // flood the player with errors, so it is taken as standing still.
            var dead = world.Has<VitalPools>(actor) && world.Read<VitalPools>(actor).IsDead;
            var heading = dead ? default : command.Heading;
            var movement = world.Read<MovementState>(actor);
            WriteMovement(
                world,
                actor,
                _fed.Add(actor)
                    ? movement with
                    {
                        Heading = heading,
                        Mode = command.Mode,
                        Sequence = command.Sequence,
                        CoastTicks = 0,
                    }
                    : movement with
                    {
                        NextHeading = heading,
                        NextMode = command.Mode,
                        NextSequence = command.Sequence,
                    }
            );
        }
    }

    private void WalkInput(in SystemContext context, World world, EntityHandle handle, MovementState movement)
    {
        if (!_fed.Contains(handle) && movement.Heading != 0)
        {
            movement =
                movement.CoastTicks >= MaxCoastTicks
                    ? movement with
                    {
                        Heading = 0,
                        CoastTicks = 0,
                    }
                    : movement with
                    {
                        CoastTicks = (byte)(movement.CoastTicks + 1),
                    };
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
                Content.Definitions.StatusEndTrigger.Move,
                commands is not null ? req => commands.Add(req) : null,
                context.Events
            );
        }

        WriteMovement(world, handle, movement with { SpeedUnitsPerTick = speed, Moving = moved });
    }

    private void WalkPath(in SystemContext context, World world, EntityHandle handle, MovementState movement)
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
        if (
            (world.Has<NpcState>(handle) && world.Read<NpcState>(handle).Target != EntityHandle.None)
            || world.Read<Position>(handle).Map != walk.Map
        )
        {
            _stage.Stop(handle);
            return false;
        }

        return true;
    }

    private void WalkScene(
        in SystemContext context,
        World world,
        EntityHandle handle,
        MovementState movement,
        in SceneWalk scene
    )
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
                handle,
                keep: world.Has<NpcState>(handle),
                reached: world.Read<Position>(handle).World == scene.Target
            );
        }

        // Ending with no heading keeps a player from coasting on after the scene.
        WriteMovement(
            world,
            handle,
            movement with
            {
                Heading = arrived ? (byte)0 : heading.Value,
                Moving = moved,
                NextHeading = 0,
                NextSequence = 0,
                CoastTicks = 0,
            }
        );
    }

    private static void Stop(World world, EntityHandle handle, MovementState movement) =>
        WriteMovement(
            world,
            handle,
            movement with
            {
                Heading = 0,
                Moving = false,
                NextHeading = 0,
                NextSequence = 0,
                CoastTicks = 0,
            }
        );

    private bool Step(in SystemContext context, World world, EntityHandle handle, Heading heading, int speed)
    {
        var position = world.Read<Position>(handle);
        IWallGrid walls = new MapWalls(_collision!, position.Map);
        if (world.Has<EventViews>(handle))
        {
            walls = _eventWalls.Set(
                new MapWalls(_collision!, position.Map),
                context.Content,
                world.Read<EventViews>(handle)
            );
        }

        // NPCs stay on the ground: their paths are planned there.
        if (world.Has<NpcState>(handle))
        {
            walls = new GroundOnlyWalls<IWallGrid>(walls);
        }

        var next = WalkStep.Move(
            walls,
            position,
            heading,
            speed,
            StatusRules.WalkModifiers(context.Content, world, handle)
        );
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
            WarpTiles.TryFollow(
                world,
                context.Content,
                context.Tick,
                context.Spatial,
                context.Events,
                _variables,
                _parties,
                ConditionRandom.For(context, handle, 0),
                handle,
                next
            );
        }

        context.Events?.Emit(
            new EntityMovedEvent(handle, position.Tile, next.Tile, next.World, next.Facing, context.Tick.Tick)
        );
        return true;
    }

    /// <summary>Writes only a change, so an idle entity is not replicated every tick.</summary>
    private static void WriteMovement(World world, EntityHandle handle, MovementState movement)
    {
        if (world.Read<MovementState>(handle) == movement)
        {
            return;
        }

        using var write = world.Write<MovementState>(handle);
        write.Value = movement;
    }

    private static void Reject(
        in SystemContext context,
        EntityHandle actor,
        uint sequence,
        CommandRejectionReason reason
    ) => context.Events?.Emit(new CommandRejectedEvent(actor, sequence, reason, context.Tick.Tick));
}
