using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Cutscenes;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Effects;
using CryBits.Gameplay.Shared.Events;

namespace CryBits.Gameplay.Server.Events;

internal sealed class VisualCommandHandler : IEventCommandHandler<VisualCommand>
{
    public EventCommandResult Run(in EventCommandContext context, VisualCommand command)
    {
        var world = context.World;
        if (
            context.Events is not { } events
            || !context.Content.Definitions.VisualEffects.TryGet(command.Visual, out _)
            || !world.Has<Position>(context.Actor)
        )
        {
            return EventCommandResult.Next;
        }

        var position = world.Read<Position>(context.Actor);
        var entity = context.Actor;
        var at = position.World;
        if (command.AtEvent)
        {
            if (!context.TryCentre(position.Map, context.Placement, out at))
            {
                return EventCommandResult.Next;
            }

            entity = EntityHandle.None;
        }
        else if (!command.Npc.IsEmpty)
        {
            if (!context.TryCast(command.Npc, out entity))
            {
                return EventCommandResult.Next;
            }

            at = world.Read<Position>(entity).World;
        }

        events.Emit(new VisualCueEvent(entity, command.Visual, position.Map, at, context.Tick.Tick));
        return EventCommandResult.Next;
    }
}

internal sealed class NoticeCommandHandler : IEventCommandHandler<NoticeCommand>
{
    public EventCommandResult Run(in EventCommandContext context, NoticeCommand command) =>
        EventCues.Emit(context, command);
}

internal sealed class SoundCommandHandler : IEventCommandHandler<SoundCommand>
{
    public EventCommandResult Run(in EventCommandContext context, SoundCommand command) =>
        EventCues.Emit(context, command);
}

internal sealed class MusicCommandHandler : IEventCommandHandler<MusicCommand>
{
    public EventCommandResult Run(in EventCommandContext context, MusicCommand command) =>
        EventCues.Emit(context, command);
}

internal static class EventCues
{
    internal static EventCommandResult Emit(in EventCommandContext context, EventCommand command)
    {
        var system = context.System;
        context.Events?.Emit(
            new EventCueEvent(
                context.Actor,
                context.Event,
                context.PageIndex,
                context.StepIndex,
                context.Tick.Tick,
                ShownValues.Of(in system, context.Actor, TextCodes.Keys(command), context.Variables)
            )
        );
        return EventCommandResult.Next;
    }
}

internal sealed class CutsceneCommandHandler : IEventCommandHandler<CutsceneCommand>
{
    public EventCommandResult Run(in EventCommandContext context, CutsceneCommand command)
    {
        if (context.Session.SceneStep != context.StepIndex)
        {
            context.Session.SceneStep = context.StepIndex;
            CutsceneStarter.TryStart(
                context.World,
                context.Content,
                context.Tick.Tick,
                context.Actor,
                command.Cutscene,
                context.Parties,
                context.Cutscenes,
                once: !command.EveryTime
            );
        }

        // The event goes on when the last one has seen or skipped it.
        if (CutsceneStarter.IsPlaying(context.World, context.Key))
        {
            return EventCommandResult.Wait("cutscene", hold: false, shown: true);
        }

        context.Session.SceneStep = -1;
        return EventCommandResult.Next;
    }
}
