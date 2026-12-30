using System.Globalization;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Requests;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Vitals;

namespace CryBits.Gameplay.Server.Events;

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
        var state = context.EventState;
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
                    if (!run.Applied && !state.GetSwitch(key.Value, ChatCommands.Shown))
                    {
                        state.Remove(key.Value, ChatCommands.CooldownKey(run.Event));
                    }
                }
                else if (placementIsEvent)
                {
                    // Only a full bag is cured by waiting. Anything that costs is not kept: it would be
                    // charged long after what caused it.
                    if (OnlyGives(command))
                    {
                        EventTriggers.Hold(state, key, run.Write());
                    }
                    else
                    {
                        EventTriggers.Dropped(key, run.Write(), "it could not be applied");
                    }
                }
                else if (run.Applied)
                {
                    state.SetText(key.Value, EventRun.ParkedKey(run.Placement), run.Write());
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
