using System.Globalization;
using CryBits.Content.Definitions;
using CryBits.Contracts.Commands;
using CryBits.Core.Ids;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Simulation.Systems.Events;

// The commands a maker adds to the chat.
public sealed partial class EventSystem
{
    private const int TicksPerSecond = 30;

    private static string CooldownKey(Guid definition) =>
        string.Create(CultureInfo.InvariantCulture, $"rpg.cd.{definition:N}");

    private void Typed(in SystemContext context, in ChatCommand command, EntityKey key)
    {
        if (!SlashLine.TryRead(command.Message.ToString() ?? string.Empty, out var name, out var rest))
        {
            return;
        }

        var actor = command.Actor;
        CommandRejectionReason? refusal = null;
        foreach (var definition in context.Content.Definitions.Events.All)
        {
            for (var index = definition.Pages.Length - 1; index >= 0; index--)
            {
                var page = definition.Pages[index];
                if (page.Trigger != EventTrigger.ChatCommand || page.About != name || page.Commands.IsEmpty)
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

                var now = context.Tick.Tick.Value;
                var wait = (long)page.CooldownSeconds * TicksPerSecond;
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

                Save(key, new EventRun(id, id, index, 0, Applied: false));
                return;
            }
        }

        if (refusal is { } reason)
        {
            Reject(context, actor, command.Sequence, reason);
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
            if (long.TryParse(words[index], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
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
