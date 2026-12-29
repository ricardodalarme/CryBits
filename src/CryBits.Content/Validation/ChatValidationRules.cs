using CryBits.Content.Definitions;

namespace CryBits.Content.Validation;

/// <summary>Reference rules for chat channels and emotes.</summary>
internal static class ChatValidationRules
{
    internal static void ValidateChatChannels(ValidationContext context)
    {
        var taken = new HashSet<string>(StringComparer.Ordinal) { "w", "r", "help" };
        foreach (var definition in context.Definitions.Get<ChatChannelDefinition>().All)
        {
            var source = ReferenceRules.Source("chat channel", definition.Id);
            var command = definition.Command;
            if (
                command.Length is 0 or > ChatChannelDefinition.MaxCommandLength
                || !command.All(static c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c))
            )
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    "Give the channel a command of 1 to 16 lower case letters or digits, such as g.",
                    source
                );
            }
            else if (!taken.Add(command))
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    $"The command /{command} is already used; give every channel its own. w, r and help are the engine's.",
                    source
                );
            }
        }
    }

    internal static void ValidateEmotes(ValidationContext context)
    {
        var commands = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in context.Definitions.Emotes.All)
        {
            var source = ReferenceRules.Source("emote", definition.Id);
            foreach (var problem in definition.Validate())
            {
                context.Error(ValidationCodes.InvalidEmote, problem, source);
            }

            if (!commands.Add(definition.Command))
            {
                context.Error(
                    ValidationCodes.InvalidEmote,
                    $"Two gestures use the command '/{definition.Command}'. Give each its own.",
                    source
                );
            }
        }
    }
}
