using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Localization;
using CryBits.Content.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Validation;

/// <summary>Verifies the dialogue and quest schema and cross-catalog reference rules.</summary>
public sealed class DialogueQuestValidationTests
{
    /// <summary>The valid fixture publishes a dialogue and a quest that resolve every reference.</summary>
    [Fact]
    public void Valid_dialogue_and_quest_pass()
    {
        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot());

        ValidationAssertions.AssertDoesNotContain(report, ValidationCodes.MissingDialogue);
        ValidationAssertions.AssertDoesNotContain(report, ValidationCodes.MissingQuest);
        ValidationAssertions.AssertDoesNotContain(report, ValidationCodes.InvalidDialogue);
        ValidationAssertions.AssertDoesNotContain(report, ValidationCodes.InvalidQuest);
        ValidationAssertions.AssertDoesNotContain(report, ValidationCodes.MissingKey);
    }

    /// <summary>An NPC that names a missing conversation is reported at the NPC definition.</summary>
    [Fact]
    public void Missing_dialogue_reference_is_reported()
    {
        var npc = ValidationTestData.CreateNpc() with { Conversation = ValidationTestData.UnknownDialogueId };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(npcs: [npc]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.MissingDialogue,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"npc/{ValidationTestData.NpcId.Value:D}")
        );
    }

    /// <summary>Every quest reference in a dialogue is checked, naming the dialogue definition.</summary>
    [Fact]
    public void Missing_quest_references_in_a_dialogue_are_reported()
    {
        var dialogue = ValidationTestData.CreateDialogue() with
        {
            Nodes =
            [
                new DialogueNode
                {
                    Key = "start",
                    Text = ValidationTestData.DialogueGreetingKey,
                    When = new DialogueCondition(ValidationTestData.UnknownQuestId, QuestState.Active, 0),
                    Choices =
                    [
                        new DialogueChoice
                        {
                            Text = ValidationTestData.DialogueAcceptKey,
                            When = new DialogueCondition(ValidationTestData.UnknownQuestId, QuestState.Available, 0),
                            StartsQuest = ValidationTestData.UnknownQuestId,
                            FinishesQuest = ValidationTestData.UnknownQuestId,
                        },
                    ],
                },
            ],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(dialogues: [dialogue]));

        var diagnostics = report
            .Diagnostics.Where(diagnostic => diagnostic.Code == ValidationCodes.MissingQuest)
            .ToArray();
        Assert.Equal(4, diagnostics.Length);
        Assert.All(diagnostics, diagnostic =>
            Assert.Equal(
                FormattableString.Invariant($"dialogue/{ValidationTestData.DialogueId.Value:D}"),
                diagnostic.Source
            )
        );
    }

    /// <summary>A quest prerequisite that names an unknown quest is reported.</summary>
    [Fact]
    public void Missing_required_quest_is_reported()
    {
        var quest = ValidationTestData.CreateQuest() with { Requires = ValidationTestData.UnknownQuestId };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(quests: [quest]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.MissingQuest,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"quest/{ValidationTestData.QuestId.Value:D}")
        );
    }

    /// <summary>A quest cannot require itself.</summary>
    [Fact]
    public void Self_required_quest_is_reported()
    {
        var quest = ValidationTestData.CreateQuest() with { Requires = ValidationTestData.QuestId };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(quests: [quest]));

        ValidationAssertions.AssertContains(report, ValidationCodes.MissingQuest, DiagnosticSeverity.Error);
    }

    /// <summary>A quest objective that names a missing NPC or item is reported.</summary>
    [Fact]
    public void Missing_quest_objective_references_are_reported()
    {
        var quest = ValidationTestData.CreateQuest() with
        {
            Objectives =
            [
                new QuestObjective(ValidationTestData.UnknownNpcId, null, 1),
                new QuestObjective(null, ValidationTestData.UnknownItemId, 1),
            ],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(quests: [quest]));

        var source = FormattableString.Invariant($"quest/{ValidationTestData.QuestId.Value:D}");
        ValidationAssertions.AssertContains(report, ValidationCodes.MissingNpc, DiagnosticSeverity.Error, source);
        ValidationAssertions.AssertContains(report, ValidationCodes.MissingItem, DiagnosticSeverity.Error, source);
    }

    /// <summary>A quest reward that names a missing item is reported.</summary>
    [Fact]
    public void Missing_quest_reward_item_is_reported()
    {
        var quest = ValidationTestData.CreateQuest() with
        {
            Rewards = [new ItemStackDefinition(ValidationTestData.UnknownItemId, 1)],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(quests: [quest]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.MissingItem,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"quest/{ValidationTestData.QuestId.Value:D}")
        );
    }

    /// <summary>A dialogue without nodes has nothing to say.</summary>
    [Fact]
    public void Dialogue_without_nodes_is_reported()
    {
        var dialogue = ValidationTestData.CreateDialogue() with { Nodes = [] };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(dialogues: [dialogue]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidDialogue,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"dialogue/{ValidationTestData.DialogueId.Value:D}")
        );
    }

    /// <summary>Two nodes with one key make the choice target ambiguous.</summary>
    [Fact]
    public void Duplicate_dialogue_node_key_is_reported()
    {
        var dialogue = ValidationTestData.CreateDialogue() with
        {
            Nodes =
            [
                new DialogueNode { Key = "same", Text = ValidationTestData.DialogueGreetingKey },
                new DialogueNode { Key = "same", Text = ValidationTestData.DialogueGreetingKey },
            ],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(dialogues: [dialogue]));

        ValidationAssertions.AssertContains(report, ValidationCodes.InvalidDialogue, DiagnosticSeverity.Error);
    }

    /// <summary>A choice that jumps to an unknown node key is reported.</summary>
    [Fact]
    public void Choice_to_a_missing_node_is_reported()
    {
        var dialogue = ValidationTestData.CreateDialogue() with
        {
            Nodes =
            [
                new DialogueNode
                {
                    Key = "start",
                    Text = ValidationTestData.DialogueGreetingKey,
                    Choices = [new DialogueChoice { Text = ValidationTestData.DialogueAcceptKey, Next = "nowhere" }],
                },
            ],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(dialogues: [dialogue]));

        ValidationAssertions.AssertContains(report, ValidationCodes.InvalidDialogue, DiagnosticSeverity.Error);
    }

    /// <summary>A node with more than the supported number of choices is reported.</summary>
    [Fact]
    public void Too_many_dialogue_choices_is_reported()
    {
        var choices = new DialogueChoice[DialogueDefinition.MaxChoices + 1];
        Array.Fill(choices, new DialogueChoice { Text = ValidationTestData.DialogueAcceptKey });
        var dialogue = ValidationTestData.CreateDialogue() with
        {
            Nodes =
            [
                new DialogueNode
                {
                    Key = "start",
                    Text = ValidationTestData.DialogueGreetingKey,
                    Choices = [.. choices],
                },
            ],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(dialogues: [dialogue]));

        ValidationAssertions.AssertContains(report, ValidationCodes.InvalidDialogue, DiagnosticSeverity.Error);
    }

    /// <summary>A quest objective must name exactly one target and a positive count.</summary>
    /// <param name="kill">Whether the objective names a kill target.</param>
    /// <param name="item">Whether the objective names an item.</param>
    /// <param name="count">The objective count.</param>
    [Theory]
    [InlineData(true, true, 1)]
    [InlineData(false, false, 1)]
    [InlineData(true, false, 0)]
    public void Malformed_quest_objective_is_reported(bool kill, bool item, int count)
    {
        var quest = ValidationTestData.CreateQuest() with
        {
            Objectives =
            [
                new QuestObjective(
                    kill ? ValidationTestData.NpcId : null,
                    item ? ValidationTestData.ItemId : null,
                    count
                ),
            ],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(quests: [quest]));

        ValidationAssertions.AssertContains(report, ValidationCodes.InvalidQuest, DiagnosticSeverity.Error);
    }

    /// <summary>A quest with more than the supported number of objectives is reported.</summary>
    [Fact]
    public void Too_many_quest_objectives_is_reported()
    {
        var objectives = new QuestObjective[QuestDefinition.MaxObjectives + 1];
        Array.Fill(objectives, new QuestObjective(ValidationTestData.NpcId, null, 1));
        var quest = ValidationTestData.CreateQuest() with { Objectives = [.. objectives] };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(quests: [quest]));

        ValidationAssertions.AssertContains(report, ValidationCodes.InvalidQuest, DiagnosticSeverity.Error);
    }

    /// <summary>A quest needs a name and non-negative level and experience limits.</summary>
    [Theory]
    [InlineData(VariableScope.Character, VariableType.Number, false)]
    [InlineData(VariableScope.World, VariableType.Number, true)]
    [InlineData(VariableScope.Character, VariableType.Text, true)]
    public void A_variable_goal_needs_a_number_or_switch_of_the_character(
        VariableScope scope,
        VariableType kind,
        bool refused
    )
    {
        var quest = ValidationTestData.CreateQuest() with
        {
            Objectives = [new QuestObjective(null, null, 1, Variable: "planks", Label: new("quest.planks"))],
        };
        var variable = new VariableDefinition
        {
            Id = new ContentId<VariableDefinition>(Guid.Parse("f0000000-0000-4000-8000-000000000001")),
            Name = new("variable.planks"),
            Key = "planks",
            Scope = scope,
            Kind = kind,
        };

        var report = ContentValidator.Validate(
            ValidationTestData.CreateSnapshot(quests: [quest], variables: [variable])
        );

        Assert.Equal(
            refused,
            report.Diagnostics.Any(static one => one.Message.Contains("goal variable", StringComparison.Ordinal))
        );
    }

    [Fact]
    public void Quest_identity_and_limits_are_validated()
    {
        var quest = ValidationTestData.CreateQuest() with
        {
            Name = LocalizationKey.Empty,
            MinLevel = -1,
            Experience = -1,
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(quests: [quest]));

        var source = FormattableString.Invariant($"quest/{ValidationTestData.QuestId.Value:D}");
        ValidationAssertions.AssertContains(report, ValidationCodes.MissingName, DiagnosticSeverity.Error, source);
        var limits = report
            .Diagnostics.Where(diagnostic =>
                diagnostic.Code == ValidationCodes.InvalidLimit && diagnostic.Source == source
            )
            .ToArray();
        Assert.Equal(2, limits.Length);
        Assert.Contains(limits, static diagnostic => diagnostic.Message.Contains("minLevel", StringComparison.Ordinal));
        Assert.Contains(limits, static diagnostic =>
            diagnostic.Message.Contains("experience", StringComparison.Ordinal)
        );
    }

    /// <summary>Node and choice text keys and the quest name are checked against the fallback locale.</summary>
    [Fact]
    public void Dialogue_and_quest_text_keys_are_checked()
    {
        var missing = new DialogueDefinition
        {
            Id = ValidationTestData.DialogueId,
            Name = LocalizationKey.Empty,
            Nodes =
            [
                new DialogueNode
                {
                    Key = "start",
                    Text = new LocalizationKey("dialogue.unknown.node"),
                    Choices = [new DialogueChoice { Text = new LocalizationKey("dialogue.unknown.choice") }],
                },
            ],
        };
        var quest = ValidationTestData.CreateQuest() with { Name = new LocalizationKey("quest.unknown.name") };

        var report = ContentValidator.Validate(
            ValidationTestData.CreateSnapshot(dialogues: [missing], quests: [quest])
        );

        var missingKeys = report
            .Diagnostics.Where(diagnostic => diagnostic.Code == ValidationCodes.MissingKey)
            .Select(diagnostic => diagnostic.Source)
            .ToArray();
        Assert.Contains("dialogue.unknown.node", missingKeys);
        Assert.Contains("dialogue.unknown.choice", missingKeys);
        Assert.Contains("quest.unknown.name", missingKeys);
    }

    /// <summary>A negative dialogue condition minLevel is reported without rejecting the readable data.</summary>
    [Fact]
    public void Negative_dialogue_condition_min_level_is_reported()
    {
        var dialogue = ValidationTestData.CreateDialogue() with
        {
            Nodes =
            [
                new DialogueNode
                {
                    Key = "start",
                    Text = ValidationTestData.DialogueGreetingKey,
                    When = new DialogueCondition(null, default, -1),
                    Choices =
                    [
                        new DialogueChoice
                        {
                            Text = ValidationTestData.DialogueAcceptKey,
                            When = new DialogueCondition(null, default, -2),
                        },
                    ],
                },
            ],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(dialogues: [dialogue]));

        var limits = report.Diagnostics.Where(diagnostic => diagnostic.Code == ValidationCodes.InvalidLimit).ToArray();
        Assert.Equal(2, limits.Length);
        Assert.All(limits, diagnostic =>
            Assert.Equal(
                FormattableString.Invariant($"dialogue/{ValidationTestData.DialogueId.Value:D}"),
                diagnostic.Source
            )
        );
        Assert.Contains(limits, static diagnostic =>
            diagnostic.Message.Contains("node 'start'", StringComparison.Ordinal)
        );
        Assert.Contains(limits, static diagnostic => diagnostic.Message.Contains("choice", StringComparison.Ordinal));
    }

    /// <summary>A single answer cannot both accept and hand in quests.</summary>
    [Fact]
    public void Choice_that_starts_and_finishes_a_quest_is_reported()
    {
        var dialogue = ValidationTestData.CreateDialogue() with
        {
            Nodes =
            [
                new DialogueNode
                {
                    Key = "start",
                    Text = ValidationTestData.DialogueGreetingKey,
                    Choices =
                    [
                        new DialogueChoice
                        {
                            Text = ValidationTestData.DialogueAcceptKey,
                            StartsQuest = ValidationTestData.QuestId,
                            FinishesQuest = ValidationTestData.QuestId,
                        },
                    ],
                },
            ],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(dialogues: [dialogue]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidDialogue,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"dialogue/{ValidationTestData.DialogueId.Value:D}")
        );
    }

    /// <summary>A quest with no objectives can never make progress and is reported.</summary>
    [Fact]
    public void Quest_without_objectives_is_reported()
    {
        var quest = ValidationTestData.CreateQuest() with { Objectives = [] };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(quests: [quest]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidQuest,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"quest/{ValidationTestData.QuestId.Value:D}")
        );
        Assert.Contains(report.Diagnostics, static diagnostic =>
            diagnostic.Code == ValidationCodes.InvalidQuest
            && diagnostic.Message.Contains("at least one objective", StringComparison.Ordinal)
        );
    }

    /// <summary>A reward with a non-positive amount is an invalid quest value, not a missing item.</summary>
    [Fact]
    public void Quest_reward_with_zero_amount_is_reported_with_an_amount_message()
    {
        var quest = ValidationTestData.CreateQuest() with
        {
            Rewards = [new ItemStackDefinition(ValidationTestData.ItemId, 0)],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(quests: [quest]));

        var diagnostic = Assert.Single(report.Diagnostics, static candidate =>
            candidate.Code == ValidationCodes.InvalidQuest
        );
        Assert.Equal(FormattableString.Invariant($"quest/{ValidationTestData.QuestId.Value:D}"), diagnostic.Source);
        Assert.Contains("amount above zero", diagnostic.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(report.Diagnostics, static candidate => candidate.Code == ValidationCodes.MissingItem);
    }

    /// <summary>A two-quest prerequisite loop is reported as a cycle.</summary>
    [Fact]
    public void Quest_prerequisite_cycle_is_reported()
    {
        var otherId = new ContentId<QuestDefinition>(Guid.Parse("aaaaaaaa-0000-0000-0000-0000000000bb"));
        var first = ValidationTestData.CreateQuest() with { Requires = otherId };
        var second = ValidationTestData.CreateQuest() with { Id = otherId, Requires = ValidationTestData.QuestId };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(quests: [first, second]));

        var cycles = report
            .Diagnostics.Where(static diagnostic =>
                diagnostic.Code == ValidationCodes.InvalidQuest
                && diagnostic.Message.Contains("cycle", StringComparison.Ordinal)
            )
            .ToArray();
        Assert.Equal(2, cycles.Length);
    }
}
