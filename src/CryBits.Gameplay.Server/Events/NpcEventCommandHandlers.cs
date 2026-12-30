using System.Globalization;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Npcs;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Spawning;

namespace CryBits.Gameplay.Server.Events;

internal sealed class HideNpcCommandHandler : IEventCommandHandler<HideNpcCommand>
{
    private static string HiddenKey(ContentId<NpcDefinition> npc) =>
        string.Create(CultureInfo.InvariantCulture, $"npc_hidden.{npc.Value:N}");

    public EventCommandResult Run(in EventCommandContext context, HideNpcCommand command)
    {
        if (!context.World.Components.TryGet<HiddenNpcs>(out _) || !context.World.Has<HiddenNpcs>(context.Actor))
        {
            return EventCommandResult.Next;
        }

        var hidden = context.World.Read<HiddenNpcs>(context.Actor);
        if (!command.Hidden)
        {
            hidden.Show(command.Npc);
        }
        else if (!hidden.TryHide(command.Npc))
        {
            EventRefusals.Reject(in context, 0, CommandRejectionReason.RateLimited);
            return EventCommandResult.Next;
        }

        if (
            context.Variables.SetSwitch(
                VariableScope.Character,
                context.Key.Value,
                HiddenKey(command.Npc),
                command.Hidden
            )
        )
        {
            using var write = context.World.Write<HiddenNpcs>(context.Actor);
            write.Value = hidden;
        }

        return EventCommandResult.Next;
    }
}

internal sealed class SpawnNpcCommandHandler : IEventCommandHandler<SpawnNpcCommand>
{
    public EventCommandResult Run(in EventCommandContext context, SpawnNpcCommand command)
    {
        var map = context.World.Read<Position>(context.Actor).Map;
        if (context.TryCentre(map, context.Placement, out var centre))
        {
            context.Stage.Spawn(
                context.Placement,
                command.Npc,
                command.Count,
                map,
                new Position(map, centre, Direction.Down).Tile
            );
        }

        return EventCommandResult.PauseAfter(context.HoldsPlayer);
    }
}

internal sealed class RemoveNpcCommandHandler : IEventCommandHandler<RemoveNpcCommand>
{
    public EventCommandResult Run(in EventCommandContext context, RemoveNpcCommand command)
    {
        var map = context.World.Read<Position>(context.Actor).Map;
        context.Stage.Remove(map, command.Npc);
        return EventCommandResult.PauseAfter(context.HoldsPlayer);
    }
}

internal sealed class FaceCommandHandler : IEventCommandHandler<FaceCommand>
{
    public EventCommandResult Run(in EventCommandContext context, FaceCommand command)
    {
        if (EventActing.WaitsFor(in context, command.Npc))
        {
            return EventCommandResult.Wait(hold: context.HoldsPlayer);
        }

        EventActing.Face(in context, command);
        return EventCommandResult.Next;
    }
}

internal sealed class WalkCommandHandler : IEventCommandHandler<WalkCommand>
{
    public EventCommandResult Run(in EventCommandContext context, WalkCommand command)
    {
        if (EventActing.Walking(in context, command))
        {
            // A player being walked is held, or their own program would walk them elsewhere.
            return EventCommandResult.Wait("walk", hold: command.Npc.IsEmpty || context.HoldsPlayer, shown: true);
        }

        return EventCommandResult.Next;
    }
}

internal static class EventActing
{
    private const int TakenWaitTicks = 20 * TickRate.DefaultHertz;

    internal static bool WaitsFor(in EventCommandContext context, ContentId<NpcDefinition> npc)
    {
        var session = context.Session;
        if (npc.IsEmpty || !context.TryCast(npc, out var cast) || !context.Stage.IsTaken(cast, context.Key))
        {
            session.TakenSince = -1;
            return false;
        }

        var now = context.Tick.Tick.Value;
        if (session.TakenSince < 0)
        {
            session.TakenSince = now;
        }

        return now - session.TakenSince < TakenWaitTicks;
    }

    internal static void Face(in EventCommandContext context, FaceCommand command)
    {
        var world = context.World;
        if (!context.TryCast(command.Npc, out var cast) || context.Stage.IsTaken(cast, context.Key))
        {
            return;
        }

        var position = world.Read<Position>(cast);
        var facing = command.Direction;
        if (facing == Direction.None)
        {
            var other = world.Read<Position>(context.Actor).World;
            if (cast == context.Actor && !context.TryCentre(position.Map, context.Placement, out other))
            {
                return;
            }

            var x = other.X - position.World.X;
            var y = other.Y - position.World.Y;
            facing =
                Math.Abs(x) > Math.Abs(y)
                    ? (x < 0 ? Direction.Left : Direction.Right)
                    : (y < 0 ? Direction.Up : Direction.Down);
        }

        if (cast != context.Actor)
        {
            // Kept where it is, so it does not turn away while the scene goes on.
            context.Stage.Walk(cast, context.Key, position.Map, position.World, position.World, goesBack: true);
            context.Stage.Arrive(cast, keep: true);
        }

        if (position.Facing != facing)
        {
            using var write = world.Write<Position>(cast);
            write.Value = position with { Facing = facing };
        }
    }

    internal static bool Walking(in EventCommandContext context, WalkCommand command)
    {
        var world = context.World;
        var session = context.Session;
        var now = context.Tick.Tick.Value;
        if (session.WalkStep != context.StepIndex)
        {
            if (WaitsFor(in context, command.Npc))
            {
                return true;
            }

            // Still taken after the wait: the scene goes on without this walk.
            if (
                !context.TryCast(command.Npc, out var cast)
                || context.Stage.IsTaken(cast, context.Key)
                || !world.Has<MovementState>(cast)
            )
            {
                return false;
            }

            var from = world.Read<Position>(cast);
            var length = command.Tiles * WorldUnits.PerTile;
            var target = command.Direction switch
            {
                Direction.Up => new WorldPosition(from.World.X, from.World.Y - length),
                Direction.Down => new WorldPosition(from.World.X, from.World.Y + length),
                Direction.Left => new WorldPosition(from.World.X - length, from.World.Y),
                _ => new WorldPosition(from.World.X + length, from.World.Y),
            };
            context.Stage.Walk(cast, context.Key, from.Map, from.World, target, goesBack: cast != context.Actor);
            session.WalkStep = context.StepIndex;
            session.Walker = cast;

            // Twice the time the way takes, so something that slows forever cannot hold the scene.
            session.ResumeAt = now + (2L * length / Math.Max(1, context.Content.Rules.Movement.WalkUnitsPerTick)) + 30;
            return true;
        }

        if (
            now < session.ResumeAt
            && context.Stage.TryGetWalk(session.Walker, out var walk)
            && walk.Owner == context.Key
            && !walk.Arrived
        )
        {
            return true;
        }

        // Another scene may have the NPC by now, and its walk is not ours to end.
        if (context.Stage.TryGetWalk(session.Walker, out var ended) && ended.Owner == context.Key)
        {
            context.Stage.Arrive(session.Walker, keep: session.Walker != context.Actor);
        }

        session.WalkStep = -1;
        return false;
    }
}
