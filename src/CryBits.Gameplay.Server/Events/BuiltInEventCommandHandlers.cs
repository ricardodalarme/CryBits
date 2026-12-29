using System.Globalization;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Contracts.Common;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Bank;
using CryBits.Gameplay.Server.Crafting;
using CryBits.Gameplay.Server.Cutscenes;
using CryBits.Gameplay.Server.Quests;
using CryBits.Gameplay.Server.Requests;
using CryBits.Gameplay.Server.Shops;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Effects;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Events;

/// <summary>The engine's event commands, each on the same handler route a game's command uses.</summary>
internal static class BuiltInEventCommands
{
    private static readonly Lazy<EventCommandHandlers> Built = new(Create);

    internal static EventCommandHandlers Handlers => Built.Value;

    internal static void Configure(ServerBuilder server)
    {
        server
            .AddEventCommandHandler(new EndCommandHandler())
            .AddEventCommandHandler(new IfCommandHandler())
            .AddEventCommandHandler(new SayCommandHandler())
            .AddEventCommandHandler(new ChoicesCommandHandler())
            .AddEventCommandHandler(new WaitCommandHandler())
            .AddEventCommandHandler(new VisualCommandHandler())
            .AddEventCommandHandler(new NoticeCommandHandler())
            .AddEventCommandHandler(new SoundCommandHandler())
            .AddEventCommandHandler(new MusicCommandHandler())
            .AddEventCommandHandler(new LookCommandHandler())
            .AddEventCommandHandler(new TitleCommandHandler())
            .AddEventCommandHandler(new NameColorCommandHandler())
            .AddEventCommandHandler(new QuestCommandHandler())
            .AddEventCommandHandler(new HideNpcCommandHandler())
            .AddEventCommandHandler(new SpawnNpcCommandHandler())
            .AddEventCommandHandler(new RemoveNpcCommandHandler())
            .AddEventCommandHandler(new CutsceneCommandHandler())
            .AddEventCommandHandler(new ShopCommandHandler())
            .AddEventCommandHandler(new CraftingCommandHandler())
            .AddEventCommandHandler(new BankCommandHandler())
            .AddEventCommandHandler(new FaceCommandHandler())
            .AddEventCommandHandler(new WalkCommandHandler())
            .AddEventCommandHandler(new EffectsCommandHandler());
    }

    private static EventCommandHandlers Create()
    {
        var game = new GameBuilder();
        Configure(game.Part<ServerBuilder>());
        var model = game.Build();
        return model.Part<ServerModel>().EventCommandHandlers;
    }
}

internal sealed class EndCommandHandler : IEventCommandHandler<EndCommand>
{
    public EventCommandResult Run(in EventCommandContext context, EndCommand command) => EventCommandResult.End;
}

internal sealed class IfCommandHandler : IEventCommandHandler<IfCommand>
{
    public EventCommandResult Run(in EventCommandContext context, IfCommand command)
    {
        var random = context.RandomFor((uint)context.StepIndex);
        return context.Holds(command.Conditions, random)
            ? EventCommandResult.NextSilent
            : EventCommandResult.NextAt(context.Jump);
    }
}

internal sealed class SayCommandHandler : IEventCommandHandler<SayCommand>
{
    public EventCommandResult Run(in EventCommandContext context, SayCommand command) => EventCommandResult.Ask(0);

    public bool TryAnswer(in EventCommandContext context, SayCommand command, AnswerEvent answer, out int nextStep)
    {
        nextStep = context.StepIndex + 1;
        return answer.Choice == AnswerEvent.Continue;
    }
}

internal sealed class ChoicesCommandHandler : IEventCommandHandler<ChoicesCommand>
{
    public EventCommandResult Run(in EventCommandContext context, ChoicesCommand command)
    {
        var offered = 0;
        for (var choice = 0; choice < command.Choices.Length; choice++)
        {
            var seed = context.RandomFor((uint)choice);
            if (context.Holds(command.Choices[choice].Conditions, seed))
            {
                offered |= 1 << choice;
            }
        }

        if (offered == 0)
        {
            return EventCommandResult.End;
        }

        var prompt = context.Views.Prompt;
        if (prompt.Choices != 0 && prompt.Step == context.StepIndex)
        {
            offered = prompt.Choices;
        }

        return EventCommandResult.Ask(offered);
    }

    public bool TryAnswer(in EventCommandContext context, ChoicesCommand command, AnswerEvent answer, out int nextStep)
    {
        var choice = answer.Choice;
        if (choice < 0 || choice >= context.Targets.Length || (context.Views.Prompt.Choices & (1 << choice)) == 0)
        {
            nextStep = 0;
            return false;
        }

        nextStep = context.Targets[choice];
        return true;
    }
}

internal sealed class WaitCommandHandler : IEventCommandHandler<WaitCommand>
{
    public EventCommandResult Run(in EventCommandContext context, WaitCommand command)
    {
        var remaining = command.Ticks;
        if (context.State.Length > 0)
        {
            if (!int.TryParse(context.State, NumberStyles.None, CultureInfo.InvariantCulture, out remaining))
            {
                remaining = command.Ticks;
            }
        }

        if (remaining <= 0)
        {
            return EventCommandResult.NextSilent;
        }

        return EventCommandResult.Wait(
            (remaining - 1).ToString(CultureInfo.InvariantCulture),
            hold: context.HoldsPlayer,
            shown: false
        );
    }
}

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

internal sealed class LookCommandHandler : IEventCommandHandler<LookCommand>
{
    public EventCommandResult Run(in EventCommandContext context, LookCommand command)
    {
        var world = context.World;
        var actor = context.Actor;
        if (
            world.Has<PlayerProfile>(actor)
            && world.Has<Appearance>(actor)
            && context.Content.Definitions.Classes.TryGet(world.Read<PlayerProfile>(actor).Class, out var owner)
            && owner.TryGetLook(command.Look.Value, out _)
            && world.Read<Appearance>(actor).Look != command.Look
        )
        {
            using var write = world.Write<Appearance>(actor);
            write.Value = write.Value with { Look = command.Look };
        }

        return EventCommandResult.Next;
    }
}

internal sealed class TitleCommandHandler : IEventCommandHandler<TitleCommand>
{
    public EventCommandResult Run(in EventCommandContext context, TitleCommand command)
    {
        EventCharacterStyle.Rename(in context, title: command.Title, color: null);
        return EventCommandResult.Next;
    }
}

internal sealed class NameColorCommandHandler : IEventCommandHandler<NameColorCommand>
{
    public EventCommandResult Run(in EventCommandContext context, NameColorCommand command)
    {
        var packed = command.Color is { } tint ? 0xFF000000u | ((uint)tint.R << 16) | ((uint)tint.G << 8) | tint.B : 0u;
        EventCharacterStyle.Rename(in context, title: null, packed);
        return EventCommandResult.Next;
    }
}

internal static class EventCharacterStyle
{
    // A null argument leaves that part as it is. Variables remember it with the character.
    internal static void Rename(in EventCommandContext context, LocalizationKey? title, uint? color)
    {
        var world = context.World;
        var actor = context.Actor;
        if (!world.Components.TryGet<NameStyle>(out _) || !world.Has<NameStyle>(actor))
        {
            return;
        }

        var key = context.Key;
        var variables = context.Variables;
        var next = world.Read<NameStyle>(actor);
        if (
            title is { } words
            && variables.SetText(
                VariableScope.Character,
                key.Value,
                NameStyle.TitleVariable,
                words.Value ?? string.Empty
            )
        )
        {
            next = next with { Title = FixedString64.From(words.Value ?? string.Empty) };
        }

        if (color is { } tint && variables.SetNumber(VariableScope.Character, key.Value, NameStyle.ColorVariable, tint))
        {
            next = next with { Color = tint };
        }

        if (next != world.Read<NameStyle>(actor))
        {
            using var write = world.Write<NameStyle>(actor);
            write.Value = next;
        }
    }
}

internal sealed class QuestCommandHandler : IEventCommandHandler<QuestCommand>
{
    public EventCommandResult Run(in EventCommandContext context, QuestCommand command)
    {
        if (context.World.Has<VitalPools>(context.Actor) && context.World.Read<VitalPools>(context.Actor).IsDead)
        {
            return EventCommandResult.HoldInPlace();
        }

        var system = context.System;
        var actor = context.Actor;
        if (!command.Finish)
        {
            if (
                QuestHandIn.TryPrepareStart(
                    in system,
                    actor,
                    command.Quest,
                    context.Variables,
                    context.Parties,
                    out var started,
                    out _,
                    context.Day
                )
            )
            {
                QuestHandIn.Commit(in system, actor, null, started, 0, context.Items);
            }

            return EventCommandResult.Next;
        }

        if (
            QuestHandIn.TryPrepareFinish(
                in system,
                actor,
                command.Quest,
                context.Reservations,
                context.Variables,
                context.Parties,
                out var inventory,
                out var log,
                out var experience,
                out var reason,
                context.Day
            )
        )
        {
            QuestHandIn.Commit(in system, actor, inventory, log, experience, context.Items);
        }
        else if (reason is CommandRejectionReason.InventoryFull or CommandRejectionReason.ReservationConflict)
        {
            // Worth telling: making room lets the next use hand it in.
            EventRefusals.Reject(in context, 0, reason);
        }

        return EventCommandResult.Next;
    }
}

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
                context.Variables,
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

internal sealed class ShopCommandHandler : IEventCommandHandler<ShopCommand>
{
    public EventCommandResult Run(in EventCommandContext context, ShopCommand command)
    {
        if (
            ShopSystem.TryOpenCounter(
                context.World,
                context.Content,
                context.Actor,
                command.Shop,
                context.Stage,
                out var reason,
                context.Hour,
                context.Variables,
                context.Parties,
                context.Tick,
                context.Day
            )
        )
        {
            context.Events?.Emit(new ShopOpenedEvent(context.Actor, command.Shop, context.Tick.Tick));
        }
        else
        {
            EventRefusals.Reject(in context, 0, reason);
        }

        return EventCommandResult.Next;
    }
}

internal sealed class CraftingCommandHandler : IEventCommandHandler<CraftingCommand>
{
    public EventCommandResult Run(in EventCommandContext context, CraftingCommand command)
    {
        _ = CraftingSystem.Open(context.World, context.Content, context.Actor, command.Station);
        return EventCommandResult.Next;
    }
}

internal sealed class BankCommandHandler : IEventCommandHandler<BankCommand>
{
    public EventCommandResult Run(in EventCommandContext context, BankCommand command)
    {
        _ = BankSystem.Open(context.World, context.Content, context.Actor, command.Bank);
        return EventCommandResult.Next;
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

internal sealed class EffectsCommandHandler : IEventCommandHandler<EffectsCommand>
{
    private static bool OnlyGives(EffectsCommand command) =>
        command.Effects.Any(static effect => effect is GiveItemEffect)
        && !command.Effects.Any(static effect =>
            effect
                is TakeItemEffect
                    or DamageEffect
                    or DrainEffect
                    or ChangeVitalEffect { Amount: < 0 }
                    or SetVariableEffect { Operation: VariableOperation.Subtract }
        );

    public EventCommandResult Run(in EventCommandContext context, EffectsCommand command)
    {
        if (context.World.Has<VitalPools>(context.Actor) && context.World.Read<VitalPools>(context.Actor).IsDead)
        {
            // Nothing reaches the dead, so what a death event gives waits until they are up.
            return EventCommandResult.HoldInPlace(shown: false);
        }

        if (context.Commands is not { } commands)
        {
            return EventCommandResult.Wait(context.State, hold: context.HoldsPlayer, shown: false);
        }

        var run = context.Run;
        var variables = context.Variables;
        var key = context.Key;
        var session = context.Session;
        var owner = context.Owner;
        var typedCommand = context.Trigger == EventTrigger.ChatCommand;
        var placementIsEvent = run.Placement == run.Event;
        var gate = run.Applied ? [] : context.Gate();
        var action = new EffectAction(0, gate, context.Seed(run.Placement))
        {
            Actor = context.Actor,

            // Nothing moved, so the event stays before this command. Had it already given something, it
            // is kept there for the next use; otherwise it simply starts over.
            OnRefused = () =>
            {
                if (typedCommand)
                {
                    // A command is not kept for later: the player types it again.
                    if (!run.Applied && !variables.GetSwitch(VariableScope.Character, key.Value, ChatCommands.Shown))
                    {
                        variables.SetNumber(VariableScope.Character, key.Value, ChatCommands.CooldownKey(run.Event), 0);
                    }
                }
                else if (placementIsEvent)
                {
                    // Only a full bag is cured by waiting. Anything that costs is not kept: it would be
                    // charged long after what caused it.
                    if (OnlyGives(command))
                    {
                        EventTriggers.Hold(variables, key, run.Write());
                    }
                    else
                    {
                        EventTriggers.Dropped(key, run.Write(), "it could not be applied");
                    }
                }
                else if (run.Applied)
                {
                    variables.SetText(
                        VariableScope.Character,
                        key.Value,
                        EventRun.ParkedKey(run.Placement),
                        run.Write()
                    );
                }

                owner.EndRun(key, session);
            },
        };

        context.MarkDirty();
        foreach (var effect in command.Effects)
        {
            var source = effect.EventCreditsUser ? context.Actor : EntityHandle.None;
            commands.Add(
                new EffectRequest(source, context.Actor, EventSelf.Bind(effect, run.Placement), Action: action)
            );
        }

        return EventCommandResult.Queued(context.HoldsPlayer);
    }
}

internal static class EventRefusals
{
    internal static void Reject(in EventCommandContext context, uint sequence, CommandRejectionReason reason) =>
        context.Events?.Emit(new CommandRejectedEvent(context.Actor, sequence, reason, context.Tick.Tick));
}
