using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Workspace;

namespace CryBits.Editor.Tests;

/// <summary>
/// Dialogue and quest editing: create, edit nodes and choices, references, warnings, undo, and folder
/// round-trip.
/// </summary>
public sealed class DialogueQuestEditorTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose()
    {
        if (Directory.Exists(_game))
        {
            Directory.Delete(_game, recursive: true);
        }
    }

    [Fact]
    public async Task QuestAndDialogue_AreCreatedEditedUndoneSavedAndReopened()
    {
        var ct = TestContext.Current.CancellationToken;
        var folder = EditorProjects.Open(_game);
        var store = new ProjectFolderStore(folder);
        using var session = new ProjectSession(folder.Snapshot, store);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);

        // Create a quest with one objective and one reward.
        module.SelectedKind = ContentType.Of<QuestDefinition>();
        module.StartNew();
        var questForm = module.Form<QuestDefinition>();
        var questId = questForm.Id;
        var itemId = folder.Snapshot.Definitions.Items.Items[0].Id;
        questForm.SetValue("Name", "Find the lost ring");
        questForm.SetValue("Description", "The elder lost a ring in the meadow.");
        questForm.SetValue("MinLevel", 2);
        questForm.SetValue("Experience", 25);
        questForm.SetValue(
            "Objectives",
            new PropertyGridListValue([
                new PropertyGridListRow([
                    ReferenceChoice.None,
                    new ReferenceChoice(itemId.Value.ToString("D"), "Item"),
                    2,
                ]),
            ])
        );
        questForm.SetValue(
            "Rewards",
            new PropertyGridListValue([
                new PropertyGridListRow([new ReferenceChoice(itemId.Value.ToString("D"), "Item"), 1]),
            ])
        );

        Assert.True(session.TryGetDraftSnapshot(out var draft));
        var quest = draft!.Definitions.Get<QuestDefinition>().Get(new ContentId<QuestDefinition>(questId));
        Assert.Equal(2, quest.Objectives.Single().Count);
        Assert.Equal(itemId, quest.Objectives.Single().Item);
        Assert.Equal(25, quest.Experience);
        Assert.Single(quest.Rewards);

        questForm.SetValue("Experience", 50);
        Assert.Equal(50, Assert.IsType<QuestDefinition>(questForm.Record).Experience);
        session.Undo();
        Assert.Equal(25, questForm.GetValue("Experience"));
        session.Redo();
        Assert.Equal(50, questForm.GetValue("Experience"));

        // Create a dialogue whose answer starts the quest and opens the shop, then continues to a node.
        module.SelectedKind = ContentType.Of<DialogueDefinition>();
        module.StartNew();
        var dialogueForm = module.DialogueForm;
        var dialogueId = dialogueForm.Id;
        var start = dialogueForm.Nodes.Single();
        start.Key = "start";
        start.Text = "Welcome, traveler.";
        start.AddChoiceCommand.Execute(null);
        var choice = start.Choices.Single();
        choice.Text = "I can help.";
        choice.OpensShop = true;
        choice.StartsQuest = choice.QuestChoices.Single(candidate => candidate.Id == questId.ToString("D"));
        module.CommitActive();

        Assert.True(session.TryGetDraftSnapshot(out draft));
        var dialogue = draft!.Definitions.Get<DialogueDefinition>().Get(new ContentId<DialogueDefinition>(dialogueId));
        Assert.Equal("Welcome, traveler.", draft.Localization.Get(dialogue.Nodes[0].Text));
        Assert.True(dialogue.Nodes[0].Choices[0].OpensShop);
        Assert.Equal(new ContentId<QuestDefinition>(questId), dialogue.Nodes[0].Choices[0].StartsQuest);
        Assert.Single(dialogue.Nodes);

        dialogueForm.AddNodeCommand.Execute(null);
        var second = dialogueForm.Nodes[1];
        second.Key = "next";
        second.Text = "Thank you.";
        dialogueForm.Commit();
        choice.Next = choice.NextOptions.Single(option => option.Id == "next");
        module.CommitActive();

        start.Text = "Welcome, friend.";
        module.CommitActive();
        Assert.True(session.TryGetDraftSnapshot(out draft));
        Assert.Equal(
            "Welcome, friend.",
            draft!.Localization.Get(
                draft
                    .Definitions.Get<DialogueDefinition>()
                    .Get(new ContentId<DialogueDefinition>(dialogueId))
                    .Nodes[0]
                    .Text
            )
        );
        session.Undo();
        Assert.Equal("Welcome, traveler.", dialogueForm.Nodes[0].Text);
        session.Redo();
        Assert.Equal("Welcome, friend.", dialogueForm.Nodes[0].Text);

        // Set an NPC's conversation reference from the generator's searchable picker.
        module.SelectedKind = ContentType.Of<NpcDefinition>();
        var npcEntry = module.Definitions[0];
        module.SelectedDefinition = npcEntry;
        module.Form<NpcDefinition>().SelectReference("Conversation", dialogueId);
        Assert.True(session.TryGetDraftSnapshot(out draft));
        var npc = draft!.Definitions.Npcs.Get(new ContentId<NpcDefinition>(npcEntry.Id));
        Assert.Equal(new ContentId<DialogueDefinition>(dialogueId), npc.Conversation);

        var result = await session.SaveAsync(ct);
        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        Assert.True(
            File.Exists(
                Path.Combine(_game, "definitions", "dialogues", FormattableString.Invariant($"{dialogueId:N}.json"))
            )
        );
        Assert.True(
            File.Exists(Path.Combine(_game, "definitions", "quests", FormattableString.Invariant($"{questId:N}.json")))
        );

        var reopened = EditorProjects.Open(_game).Snapshot;
        var savedQuest = reopened.Definitions.Get<QuestDefinition>().Get(new ContentId<QuestDefinition>(questId));
        Assert.Equal(50, savedQuest.Experience);
        Assert.Equal("Find the lost ring", reopened.Localization.Get(savedQuest.Name));
        Assert.Equal(2, savedQuest.Objectives.Single().Count);
        Assert.Equal(itemId, savedQuest.Rewards.Single().Item);
        var savedDialogue = reopened
            .Definitions.Get<DialogueDefinition>()
            .Get(new ContentId<DialogueDefinition>(dialogueId));
        Assert.Equal(2, savedDialogue.Nodes.Length);
        Assert.Equal("Welcome, friend.", reopened.Localization.Get(savedDialogue.Nodes[0].Text));
        Assert.Equal("I can help.", reopened.Localization.Get(savedDialogue.Nodes[0].Choices[0].Text));
        Assert.Equal("next", savedDialogue.Nodes[0].Choices[0].Next);
        Assert.Equal(new ContentId<QuestDefinition>(questId), savedDialogue.Nodes[0].Choices[0].StartsQuest);
        Assert.Equal(
            new ContentId<DialogueDefinition>(dialogueId),
            reopened.Definitions.Npcs.Get(new ContentId<NpcDefinition>(npcEntry.Id)).Conversation
        );
    }

    [Fact]
    public async Task DialogueRules_AreEditedSavedAndKeptAcrossLaterEdits()
    {
        var folder = EditorProjects.Open(_game);
        using var session = new ProjectSession(folder.Snapshot, new ProjectFolderStore(folder));
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = ContentType.Of<DialogueDefinition>();
        module.StartNew();
        var form = module.DialogueForm;
        var itemId = folder.Snapshot.Definitions.Items.Items[0].Id;
        var start = form.Nodes.Single();
        start.Text = "Who goes there?";
        start.AddChoiceCommand.Execute(null);
        var choice = start.Choices.Single();
        choice.Text = "A friend with a key.";
        var item = choice
            .ConditionColumns.Single(column => column.Name == "Item")
            .Choices!.Single(entry => entry.Id == itemId.Value.ToString("D"));

        choice.Conditions = Row(choice.ConditionColumns, ("Kind", "Has item"), ("Item", item), ("Amount", 2));
        choice.Effects = Row(
            choice.EffectColumns,
            ("Kind", "Set variable"),
            ("Key", "gate_open"),
            ("Value", 1L),
            ("ChancePercent", 100)
        );
        choice.Text = "A friend.";
        form.Commit();

        var result = await session.SaveAsync(TestContext.Current.CancellationToken);
        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        var saved = EditorProjects
            .Open(_game)
            .Snapshot.Definitions.Get<DialogueDefinition>()
            .Get(new ContentId<DialogueDefinition>(form.Id))
            .Nodes[0]
            .Choices[0];
        Assert.Equal(new HasItemCondition(itemId, 2), Assert.Single(saved.Conditions));
        var effect = Assert.IsType<SetVariableEffect>(Assert.Single(saved.Effects));
        Assert.Equal(("gate_open", 1L), (effect.Key, effect.Value));
    }

    private static PropertyGridListValue Row(
        IReadOnlyList<PropertyGridListColumn> columns,
        params (string Column, object Value)[] values
    )
    {
        var cells = columns.Select(static column => column.DefaultValue).ToArray();
        foreach (var (name, value) in values)
        {
            var index = columns.Select(static column => column.Name).ToList().IndexOf(name);
            // Enum cells are picked from the column's own options by name.
            cells[index] = columns[index].Options is { } options
                ? options.Single(option => option.ToString() == (string)value)
                : value;
        }

        return new PropertyGridListValue([new PropertyGridListRow(cells)]);
    }

    [Fact]
    public async Task DialogueEditor_WarnsAboutBrokenChoicesNoEndAndCombinedQuests()
    {
        var ct = TestContext.Current.CancellationToken;
        var snapshot = StorySnapshot(
            nodes:
            [
                new DialogueNode
                {
                    Key = "start",
                    Text = new LocalizationKey("npc.test.dialogue"),
                    Choices =
                    [
                        new DialogueChoice
                        {
                            Text = new LocalizationKey("npc.test.dialogue"),
                            Next = "missing",
                            StartsQuest = TestQuestId,
                            FinishesQuest = TestQuestId,
                        },
                    ],
                },
            ]
        );
        var gateway = new FakeContentStore { BaseSnapshot = snapshot };
        using var session = new ProjectSession(snapshot, gateway);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = ContentType.Of<DialogueDefinition>();

        Assert.Contains(module.EditorDiagnostics, diagnostic =>
            diagnostic.Code == DefinitionFormIssue.BrokenChoiceTarget
        );
        Assert.Contains(module.EditorDiagnostics, diagnostic => diagnostic.Code == DefinitionFormIssue.StartAndFinish);
        Assert.Contains(module.EditorDiagnostics, diagnostic =>
            diagnostic.Code == DefinitionFormIssue.ChoiceWithoutEnd
        );
        Assert.All(module.EditorDiagnostics, diagnostic =>
            Assert.Equal($"dialogue/{TestDialogueId.Value:D}", diagnostic.Source)
        );

        var validation = await session.ValidateAsync(ct);
        Assert.Contains(validation.Diagnostics, diagnostic =>
            diagnostic.Code == ValidationCodes.InvalidDialogue && diagnostic.Severity == DiagnosticSeverity.Error
        );

        // Fix the broken reference to a self loop: the editor still warns that nothing ends.
        var form = module.DialogueForm;
        var choice = form.Nodes[0].Choices[0];
        choice.Next = choice.NextOptions.Single(option => option.Id == "start");
        choice.FinishesQuest = ReferenceChoice.None;
        module.CommitActive();

        Assert.DoesNotContain(module.EditorDiagnostics, diagnostic =>
            diagnostic.Code == DefinitionFormIssue.BrokenChoiceTarget
        );
        Assert.DoesNotContain(module.EditorDiagnostics, diagnostic =>
            diagnostic.Code == DefinitionFormIssue.StartAndFinish
        );
        Assert.Contains(module.EditorDiagnostics, diagnostic =>
            diagnostic.Code == DefinitionFormIssue.ChoiceWithoutEnd
        );

        // End the conversation: no dialog warning remains.
        choice.Next = choice.NextOptions.Single(option => option.IsNone);
        module.CommitActive();
        Assert.DoesNotContain(module.EditorDiagnostics, diagnostic =>
            diagnostic.Code == DefinitionFormIssue.ChoiceWithoutEnd
        );
    }

    [Fact]
    public async Task MissingQuestReferences_WarnOnQuestsAndDialogues()
    {
        var ct = TestContext.Current.CancellationToken;
        var missingQuest = new ContentId<QuestDefinition>(Guid.Parse("f1000000-0000-4000-8000-0000000000f1"));
        var snapshot = StorySnapshot(
            nodes:
            [
                new DialogueNode
                {
                    Key = "start",
                    Text = new LocalizationKey("npc.test.dialogue"),
                    When = new DialogueCondition(missingQuest, QuestState.Active, 0),
                    Choices =
                    [
                        new DialogueChoice
                        {
                            Text = new LocalizationKey("npc.test.dialogue"),
                            StartsQuest = missingQuest,
                        },
                    ],
                },
            ],
            questRequires: missingQuest
        );
        var gateway = new FakeContentStore { BaseSnapshot = snapshot };
        using var session = new ProjectSession(snapshot, gateway);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);

        module.SelectedKind = ContentType.Of<DialogueDefinition>();
        Assert.Contains(module.EditorDiagnostics, diagnostic =>
            diagnostic.Code == DefinitionFormIssue.MissingReference
        );

        module.SelectedKind = ContentType.Of<QuestDefinition>();
        Assert.Contains(module.EditorDiagnostics, diagnostic =>
            diagnostic.Code == DefinitionFormIssue.MissingReference
        );

        var validation = await session.ValidateAsync(ct);
        Assert.Contains(validation.Diagnostics, diagnostic => diagnostic.Code == ValidationCodes.MissingQuest);
        Assert.DoesNotContain(validation.Diagnostics, static diagnostic =>
            diagnostic.Severity == DiagnosticSeverity.Warning
        );
    }

    [Fact]
    public void NewDialogue_HasAStartingNodeAndCanBeDeleted()
    {
        using var session = CreateSession(StorySnapshot(nodes: []));
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = ContentType.Of<DialogueDefinition>();
        module.StartNew();

        Assert.Equal("start", module.DialogueForm.Nodes.Single().Key);
        Assert.True(module.DialogueForm.IsNew);
        Assert.Single(module.DialogueForm.Nodes[0].QuestChoices, static choice => choice.IsNone);

        module.DialogueForm.Nodes[0].Text = "Hello.";
        module.CommitActive();
        Assert.Contains(module.Definitions, entry => entry.Id == module.DialogueForm.Id);
        Assert.Single(session.Diff().Changes, change => change.Path.Type == ContentType.Of<DialogueDefinition>());

        var dialogueId = module.DialogueForm.Id;
        module.SelectedDefinition = module.Definitions.Single(entry => entry.Id == dialogueId);
        module.Delete();
        Assert.DoesNotContain(module.Definitions, entry => entry.Id == dialogueId);
        Assert.DoesNotContain(session.Diff().Changes, change =>
            change.Path.Type == ContentType.Of<DialogueDefinition>()
        );
    }

    private static readonly ContentId<QuestDefinition> TestQuestId = new(
        Guid.Parse("f1000000-0000-4000-8000-0000000000a1")
    );

    private static readonly ContentId<DialogueDefinition> TestDialogueId = new(
        Guid.Parse("f1000000-0000-4000-8000-0000000000b1")
    );

    private static ProjectSession CreateSession(ContentSnapshot snapshot) =>
        new(snapshot, new FakeContentStore { BaseSnapshot = snapshot });

    private static ContentSnapshot StorySnapshot(
        ImmutableArray<DialogueNode> nodes,
        ContentId<QuestDefinition>? questRequires = null
    )
    {
        var baseSnapshot = EditorTestData.DefinitionBase();
        var dialogue = new DialogueDefinition
        {
            Id = TestDialogueId,
            Name = LocalizationKey.Empty,
            Nodes = nodes,
        };
        var quest = new QuestDefinition
        {
            Id = TestQuestId,
            Name = new LocalizationKey("npc.test.name"),
            Description = new LocalizationKey("npc.test.dialogue"),
            Requires = questRequires,
            Objectives = [new QuestObjective(null, new ContentId<ItemDefinition>(EditorTestData.ItemId.Value), 1)],
        };
        var definitions = new DefinitionSet(
            baseSnapshot.Definitions.Classes,
            baseSnapshot.Definitions.Items,
            baseSnapshot.Definitions.Npcs,
            baseSnapshot.Definitions.Shops,
            baseSnapshot.Definitions.Tilesets
        )
        {
            Dialogues = new DefinitionCatalog<DialogueDefinition>([dialogue]),
            Quests = new DefinitionCatalog<QuestDefinition>([quest]),
        };
        return new ContentSnapshot(
            baseSnapshot.Revision,
            baseSnapshot.SchemaVersion,
            definitions,
            baseSnapshot.Maps,
            baseSnapshot.Assets,
            baseSnapshot.Rules,
            baseSnapshot.Localization
        );
    }
}
