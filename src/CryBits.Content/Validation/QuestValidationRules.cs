using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Quests;
using CryBits.Core.Ids;

namespace CryBits.Content.Validation;

/// <summary>Reference rules for quest definitions and prerequisite cycles.</summary>
internal static class QuestValidationRules
{
    internal static void ValidateQuest(ValidationContext context, QuestDefinition definition)
    {
        var source = ReferenceRules.Source("quest", definition.Id);
        void Fail(string code, string message) => context.Error(code, message, source);

        if (definition.Objectives.Length == 0)
        {
            Fail(ValidationCodes.InvalidQuest, "A quest needs at least one objective.");
        }

        if (definition.Objectives.Length > QuestDefinition.MaxObjectives)
        {
            Fail(
                ValidationCodes.InvalidQuest,
                FormattableString.Invariant($"A quest can have at most {QuestDefinition.MaxObjectives} objectives.")
            );
        }

        foreach (var objective in definition.Objectives)
        {
            var kinds =
                (objective.Kill.HasValue ? 1 : 0)
                + (objective.Item.HasValue ? 1 : 0)
                + (objective.Talk.HasValue ? 1 : 0)
                + (objective.Reach.HasValue ? 1 : 0)
                + (string.IsNullOrEmpty(objective.Variable) ? 0 : 1);
            if (kinds != 1 || objective.Count <= 0)
            {
                Fail(
                    ValidationCodes.InvalidQuest,
                    "An objective needs exactly one of 'kill', 'item', 'talk', 'reach' or 'variable', and a 'count' above zero."
                );
            }

            if (objective.Talk is { } speaker)
            {
                if (
                    context.TryGetNpc(speaker, out var spoken)
                    && spoken.Conversation is null
                    && spoken.Dialogue is null
                    && spoken.Shop is null
                )
                {
                    Fail(ValidationCodes.InvalidQuest, "An NPC to talk to needs a dialogue, a line or a shop.");
                }
            }

            if (!string.IsNullOrEmpty(objective.Variable))
            {
                if (!VariableDefinition.IsValidKey(objective.Variable))
                {
                    Fail(ValidationCodes.InvalidQuest, "A variable goal needs a variable name such as 'bridge.built'.");
                }

                // Only a number or switch of the player is read; anything else would never complete.
                var declared = context.Definitions.Variables.Items.Where(one => one.Key == objective.Variable).ToList();
                if (
                    declared.Count > 0
                    && !declared.Any(static one =>
                        one.Scope == VariableScope.Character && one.Kind != VariableType.Text
                    )
                )
                {
                    Fail(
                        ValidationCodes.InvalidQuest,
                        FormattableString.Invariant(
                            $"The goal variable '{objective.Variable}' must be a switch or number of the character."
                        )
                    );
                }

                if (objective.Label.IsEmpty)
                {
                    Fail(
                        ValidationCodes.InvalidQuest,
                        "A variable goal needs goal text, or players cannot know what to do."
                    );
                }
            }
        }

        foreach (var reward in definition.Rewards)
        {
            if (reward.Amount <= 0)
            {
                Fail(
                    ValidationCodes.InvalidQuest,
                    FormattableString.Invariant(
                        $"The reward '{reward.Item.Value:D}' needs an amount above zero, but it is {reward.Amount}."
                    )
                );
            }
        }

        if (definition.Requires == definition.Id)
        {
            Fail(ValidationCodes.MissingQuest, "The quest field 'requires' must name another existing quest.");
        }
    }

    internal static void ValidateQuestCycles(ValidationContext context)
    {
        var quests = context.Definitions.Get<QuestDefinition>();
        foreach (var definition in quests.All)
        {
            if (definition.Requires is not { } required || required == definition.Id)
            {
                continue;
            }

            var visited = new HashSet<Guid> { definition.Id.Value };
            ContentId<QuestDefinition>? current = required;
            while (current is { } id && quests.TryGet(id, out var quest))
            {
                if (!visited.Add(id.Value))
                {
                    context.Error(
                        ValidationCodes.InvalidQuest,
                        FormattableString.Invariant(
                            $"The quest prerequisite chain of '{definition.Id.Value:D}' forms a cycle."
                        ),
                        ReferenceRules.Source("quest", definition.Id)
                    );
                    break;
                }

                current = quest.Requires;
            }
        }
    }
}
