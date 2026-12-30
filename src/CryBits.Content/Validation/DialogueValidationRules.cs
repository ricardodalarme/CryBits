using CryBits.Content.Definitions.Dialogues;

namespace CryBits.Content.Validation;

/// <summary>Reference rules for dialogue definitions.</summary>
internal static class DialogueValidationRules
{
    internal static void ValidateDialogue(ValidationContext context, DialogueDefinition definition)
    {
        var source = ReferenceRules.Source("dialogue", definition.Id);
        void Fail(string code, string message) => context.Error(code, message, source);

        if (definition.Nodes.Length == 0)
        {
            Fail(ValidationCodes.InvalidDialogue, "The dialogue has no nodes, so there is nothing to say.");
        }

        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in definition.Nodes)
        {
            if (string.IsNullOrWhiteSpace(node.Key))
            {
                Fail(ValidationCodes.InvalidDialogue, "A line has no key. Give every line its own key.");
            }

            if (node.Text.IsEmpty)
            {
                context.Warning(ValidationCodes.InvalidDialogue, $"The line '{node.Key}' has no text.", source);
            }

            if (!keys.Add(node.Key))
            {
                Fail(ValidationCodes.InvalidDialogue, $"Two nodes are named '{node.Key}'. Give each its own key.");
            }
        }

        foreach (var node in definition.Nodes)
        {
            if (node.Choices.Length > DialogueDefinition.MaxChoices)
            {
                Fail(
                    ValidationCodes.InvalidDialogue,
                    FormattableString.Invariant(
                        $"Node '{node.Key}' has more than {DialogueDefinition.MaxChoices} choices."
                    )
                );
            }

            if (node.When.MinLevel < 0)
            {
                context.Error(
                    ValidationCodes.InvalidLimit,
                    FormattableString.Invariant(
                        $"The dialogue node '{node.Key}' minLevel must not be negative, but it is {node.When.MinLevel}."
                    ),
                    source
                );
            }

            foreach (var choice in node.Choices)
            {
                if (choice.When.MinLevel < 0)
                {
                    context.Error(
                        ValidationCodes.InvalidLimit,
                        FormattableString.Invariant(
                            $"A choice of node '{node.Key}' has a negative minLevel of {choice.When.MinLevel}."
                        ),
                        source
                    );
                }

                if (choice.StartsQuest is not null && choice.FinishesQuest is not null)
                {
                    Fail(
                        ValidationCodes.InvalidDialogue,
                        $"A choice of node '{node.Key}' cannot both start and finish a quest."
                    );
                }

                if (choice.Next is { } next && !keys.Contains(next))
                {
                    Fail(
                        ValidationCodes.InvalidDialogue,
                        $"A choice of node '{node.Key}' goes to '{next}', but no node has that key."
                    );
                }
            }
        }
    }
}
