using System.Globalization;
using CryBits.Content.Definitions;
using CryBits.Contracts.Common;
using CryBits.Contracts.Modules;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Chat;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Events;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Events;

// The commands a maker adds to the chat.
public sealed partial class EventSystem
{
    // Whether the running command has done something its player could see, which keeps its cooldown.
    private const string Shown = "rpg.cmd.shown";

    private static string CooldownKey(Guid definition) =>
        string.Create(CultureInfo.InvariantCulture, $"rpg.cd.{definition:N}");

    private void Typed(in SystemContext context, in PlayerCommand<SendChat> command, EntityKey key)
    {
        if (
            !ChatSystem.TrySanitize(FixedString256.From(command.Command.Message), out var line)
            || !SlashLine.TryRead(line.ToString() ?? string.Empty, out var name, out var rest)
        )
        {
            return;
        }

        var actor = command.Actor;
        if (name == SlashLine.Help)
        {
            ListCommands(context, actor);
            return;
        }

        CommandRejectionReason? refusal = null;
        foreach (var definition in context.Content.Definitions.Events.All)
        {
            for (var index = definition.Pages.Length - 1; index >= 0; index--)
            {
                var page = definition.Pages[index];
                if (page.Trigger != EventTrigger.ChatCommand || page.About != name)
                {
                    continue;
                }

                if (HasRun(key))
                {
                    Reject(context, actor, command.Sequence, CommandRejectionReason.InvalidState);
                    return;
                }

                // What was typed is set before the conditions are looked at, as they may be about it.
                if (!TryTake(key, page, rest))
                {
                    refusal ??= CommandRejectionReason.InvalidMessage;
                    continue;
                }

                var id = definition.Id.Value;
                if (!PageHolds(context, actor, id, page))
                {
                    refusal = CommandRejectionReason.Unauthorized;
                    continue;
                }

                // A page without commands is how a command says "already done".
                if (page.Commands.IsEmpty)
                {
                    return;
                }

                var now = context.Tick.Tick.Value;
                var wait = (long)page.CooldownSeconds * context.Tick.Rate.Hertz;
                var ready = _variables.GetCharacterNumber(key, CooldownKey(id));

                // Ticks start again with the server, so a time further off than the wait is from before.
                if (ready > now && ready - now <= wait)
                {
                    Reject(context, actor, command.Sequence, CommandRejectionReason.OnCooldown);
                    return;
                }

                if (wait > 0)
                {
                    _variables.SetNumber(VariableScope.Character, key.Value, CooldownKey(id), now + wait);
                }

                _variables.SetSwitch(VariableScope.Character, key.Value, Shown, false);
                Save(key, new EventRun(id, id, index, 0, Applied: false));
                return;
            }
        }

        if (refusal is { } reason)
        {
            Reject(context, actor, command.Sequence, reason);
        }
    }

    // Tells the player's program which commands would do something for them now, one cue for each.
    private void ListCommands(in SystemContext context, EntityHandle actor)
    {
        var listed = new SortedDictionary<string, (ContentId<EventDefinition> Event, int Page)>(StringComparer.Ordinal);
        var decided = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in context.Content.Definitions.Events.All)
        {
            for (var index = definition.Pages.Length - 1; index >= 0; index--)
            {
                var page = definition.Pages[index];
                if (page.Trigger != EventTrigger.ChatCommand || decided.Contains(page.About))
                {
                    continue;
                }

                // Conditions about what is typed cannot be judged before it is typed.
                var typed = page.Conditions.Any(AsksWhatWasTyped);
                if (typed ? page.Commands.IsEmpty : !PageHolds(context, actor, definition.Id.Value, page))
                {
                    continue;
                }

                decided.Add(page.About);
                for (var described = index; !page.Commands.IsEmpty && described >= 0; described--)
                {
                    var other = definition.Pages[described];
                    if (other.Trigger == EventTrigger.ChatCommand && other.About == page.About && !other.Help.IsEmpty)
                    {
                        listed[page.About] = (definition.Id, described);
                        break;
                    }
                }
            }
        }

        foreach (var (id, page) in listed.Values)
        {
            context.Events?.Emit(new EventCueEvent(actor, id, page, EventCueEvent.CommandListed, context.Tick.Tick));
        }
    }

    private static bool AsksWhatWasTyped(Condition condition) =>
        condition switch
        {
            VariableCondition variable => variable.Key.StartsWith("arg.", StringComparison.Ordinal)
                || variable.OtherKey?.StartsWith("arg.", StringComparison.Ordinal) == true,
            FormulaCondition formula => formula.Expression.Contains("arg.", StringComparison.Ordinal),
            AllCondition all => all.Conditions.Any(AsksWhatWasTyped),
            AnyCondition any => any.Conditions.Any(AsksWhatWasTyped),
            NoneCondition none => none.Conditions.Any(AsksWhatWasTyped),
            _ => false,
        };

    // Waiting and branching show nothing; an effect that was applied is known from the run itself.
    private void Remember(EntityKey key, EventCommand command)
    {
        if (command is not (IfCommand or WaitCommand or BreakCommand or EndCommand or EffectsCommand))
        {
            _variables.SetSwitch(VariableScope.Character, key.Value, Shown, true);
        }
    }

    // The words after the name, one to each value and the rest to the last.
    private bool TryTake(EntityKey key, EventPage page, string rest)
    {
        if (page.Values.IsEmpty)
        {
            return rest.Length == 0;
        }

        var words = rest.Split(' ', page.Values.Length, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length != page.Values.Length)
        {
            return false;
        }

        for (var index = 0; index < words.Length; index++)
        {
            var variable = "arg." + page.Values[index];
            if (
                long.TryParse(words[index], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
            )
            {
                _variables.SetNumber(VariableScope.Character, key.Value, variable, number);
            }
            else
            {
                _variables.SetText(VariableScope.Character, key.Value, variable, words[index]);
            }
        }

        return true;
    }
}
