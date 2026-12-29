using System.Globalization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Chat;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Events;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Events;

/// <summary>The variable names shared by the commands a maker adds to the chat.</summary>
internal static class ChatCommands
{
    // Whether the running command has done something its player could see, which keeps its cooldown.
    internal const string Shown = "cmd.shown";

    internal static string CooldownKey(Guid definition) =>
        string.Create(CultureInfo.InvariantCulture, $"cd.{definition:N}");
}

/// <summary>Handles slash commands authored as event pages.</summary>
internal static class EventChatCommands
{
    internal static void Typed(
        in SystemContext context,
        in PlayerCommand<SendChat> command,
        EntityKey key,
        EventStateStore state,
        VariableStore variables,
        EventPages pages
    )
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
            ListCommands(context, actor, pages);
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

                if (state.TryGet(key.Value, EventRun.Key, out var active) && EventRun.TryRead(active.TextValue, out _))
                {
                    Reject(context, actor, command.Sequence, CommandRejectionReason.InvalidState);
                    return;
                }

                // What was typed is set before the conditions are looked at, as they may be about it.
                if (!TryTake(variables, key, page, rest))
                {
                    refusal ??= CommandRejectionReason.InvalidMessage;
                    continue;
                }

                var id = definition.Id.Value;
                if (!pages.PageHolds(in context, actor, id, page))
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
                var ready = state.GetNumber(key.Value, ChatCommands.CooldownKey(id));

                // Ticks start again with the server, so a time further off than the wait is from before.
                if (ready > now && ready - now <= wait)
                {
                    Reject(context, actor, command.Sequence, CommandRejectionReason.OnCooldown);
                    return;
                }

                if (wait > 0)
                {
                    state.SetNumber(key.Value, ChatCommands.CooldownKey(id), now + wait);
                }

                state.SetSwitch(key.Value, ChatCommands.Shown, false);
                state.SetText(key.Value, EventRun.Key, new EventRun(id, id, index, 0, Applied: false).Write());
                return;
            }
        }

        if (refusal is { } reason)
        {
            Reject(context, actor, command.Sequence, reason);
        }
    }

    // Tells the player's program which commands would do something for them now, one cue for each.
    private static void ListCommands(in SystemContext context, EntityHandle actor, EventPages pages)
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
                if (typed ? page.Commands.IsEmpty : !pages.PageHolds(in context, actor, definition.Id.Value, page))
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

    // The words after the name, one to each value and the rest to the last.
    private static bool TryTake(VariableStore variables, EntityKey key, EventPage page, string rest)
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
                variables.SetNumber(VariableScope.Character, key.Value, variable, number);
            }
            else
            {
                variables.SetText(VariableScope.Character, key.Value, variable, words[index]);
            }
        }

        return true;
    }

    private static void Reject(
        in SystemContext context,
        EntityHandle actor,
        uint sequence,
        CommandRejectionReason reason
    ) => context.Events?.Emit(new CommandRejectedEvent(actor, sequence, reason, context.Tick.Tick));
}
