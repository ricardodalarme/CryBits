using CryBits.Editor.Services;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Folders;
using CryBits.Core.Ids;
using Xunit;

namespace CryBits.Editor.Tests;

/// <summary>Verifies a project folder round-trips NPC conversations, dialogues, and quests.</summary>
public sealed class DialogueQuestFolderTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    private static readonly ContentId<DialogueDefinition> DialogueId =
        new(Guid.Parse("d1000000-0000-4000-8000-0000000000d1"));

    private static readonly ContentId<QuestDefinition> QuestId =
        new(Guid.Parse("d1000000-0000-4000-8000-0000000000e1"));

    public void Dispose()
    {
        if (Directory.Exists(_game))
        {
            Directory.Delete(_game, recursive: true);
        }
    }

    [Fact]
    public void Dialogue_quest_and_conversation_save_and_reopen()
    {
        var folder = EditorProjects.Open(_game);
        var snapshot = folder.Snapshot;
        var key = snapshot.Localization.Locales[snapshot.Localization.FallbackLocale]
            .EntriesSortedByKey[0].Key;
        var item = snapshot.Definitions.Items.Items[0].Id;
        var originalNpc = snapshot.Definitions.Npcs.Items[0];
        var npc = originalNpc with { Conversation = DialogueId };
        var dialogue = new DialogueDefinition
        {
            Id = DialogueId,
            // The authored dialogue schema has no name or description fields; they drop consistently.
            Name = key,
            Description = key,
            Nodes =
            [
                new DialogueNode
                {
                    Key = "start",
                    Text = key,
                    Choices =
                    [
                        new DialogueChoice
                        {
                            Text = key,
                            StartsQuest = QuestId,
                        },
                    ],
                },
            ],
        };
        var quest = new QuestDefinition
        {
            Id = QuestId,
            Name = key,
            Description = key,
            MinLevel = 1,
            Objectives = [new QuestObjective(null, item, 2)],
            Experience = 25,
            Rewards = [new ItemStackDefinition(item, 1)],
        };

        var draft = WithDefinitions(
            snapshot,
            new DefinitionSet(
                snapshot.Definitions.Classes,
                snapshot.Definitions.Items,
                new DefinitionCatalog<NpcDefinition>(
                    [.. snapshot.Definitions.Npcs.Items.Select(candidate => candidate.Id == npc.Id ? npc : candidate)]),
                snapshot.Definitions.Shops,
                snapshot.Definitions.Tilesets)
            {
                Dialogues = new DefinitionCatalog<DialogueDefinition>(
                    [.. snapshot.Definitions.Dialogues.Items, dialogue]),
                Quests = new DefinitionCatalog<QuestDefinition>(
                    [.. snapshot.Definitions.Quests.Items, quest]),
                Weathers = snapshot.Definitions.Weathers,
                LootTables = snapshot.Definitions.LootTables,
                Banks = snapshot.Definitions.Banks,
                CraftingStations = snapshot.Definitions.CraftingStations,
                Recipes = snapshot.Definitions.Recipes,
                GatheringSpots = snapshot.Definitions.GatheringSpots,
                Professions = snapshot.Definitions.Professions,
                VisualEffects = snapshot.Definitions.VisualEffects,
            }.With(snapshot.Definitions.Get<CutsceneDefinition>()));

        var written = folder.Save(draft);

        var dialogueFile = $"definitions/dialogues-{DialogueId.Value:N}.json";
        var questFile = $"definitions/quests-{QuestId.Value:N}.json";
        Assert.Contains(dialogueFile, written);
        Assert.Contains(questFile, written);
        var dialogueJson = File.ReadAllText(Path.Combine(_game, dialogueFile));
        Assert.Contains("\"name\"", dialogueJson, StringComparison.Ordinal);
        Assert.Contains("\"description\"", dialogueJson, StringComparison.Ordinal);
        Assert.Contains("\"startsQuest\"", dialogueJson, StringComparison.Ordinal);

        var reopened = EditorProjects.Open(_game).Snapshot;
        var savedDialogue = Assert.Single(
            reopened.Definitions.Get<DialogueDefinition>().Items,
            candidate => candidate.Id == DialogueId);
        Assert.Equal(dialogue.Name, savedDialogue.Name);
        Assert.Equal(dialogue.Description, savedDialogue.Description);
        Assert.Equal("start", savedDialogue.Nodes[0].Key);
        Assert.Equal(key, savedDialogue.Nodes[0].Text);
        Assert.Equal(QuestId, savedDialogue.Nodes[0].Choices[0].StartsQuest);
        var savedQuest = Assert.Single(
            reopened.Definitions.Get<QuestDefinition>().Items,
            candidate => candidate.Id == QuestId);
        Assert.Equal(key, savedQuest.Name);
        Assert.Equal(key, savedQuest.Description);
        Assert.Equal(1, savedQuest.MinLevel);
        Assert.Equal(2, savedQuest.Objectives[0].Count);
        Assert.Equal(item, savedQuest.Objectives[0].Item);
        Assert.Equal(25, savedQuest.Experience);
        Assert.Equal(item, savedQuest.Rewards[0].Item);
        Assert.Equal(1, savedQuest.Rewards[0].Amount);
        var savedNpc = Assert.Single(
            reopened.Definitions.Npcs.Items,
            candidate => candidate.Id == originalNpc.Id);
        Assert.Equal(DialogueId, savedNpc.Conversation);

        var updatedDialogue = savedDialogue with
        {
            Nodes =
            [
                savedDialogue.Nodes[0] with
                {
                    Choices = [savedDialogue.Nodes[0].Choices[0] with { Next = "start" }],
                },
            ],
        };
        var updatedQuest = savedQuest with { Experience = 40 };
        var savedFolder = EditorProjects.Open(_game);
        var updated = WithDefinitions(
            savedFolder.Snapshot,
            new DefinitionSet(
                savedFolder.Snapshot.Definitions.Classes,
                savedFolder.Snapshot.Definitions.Items,
                savedFolder.Snapshot.Definitions.Npcs,
                savedFolder.Snapshot.Definitions.Shops,
                savedFolder.Snapshot.Definitions.Tilesets)
            {
                Dialogues = new DefinitionCatalog<DialogueDefinition>(
                [
                    .. savedFolder.Snapshot.Definitions.Dialogues.Items
                        .Where(candidate => candidate.Id != DialogueId),
                    updatedDialogue,
                ]),
                Quests = new DefinitionCatalog<QuestDefinition>(
                [
                    .. savedFolder.Snapshot.Definitions.Quests.Items
                        .Where(candidate => candidate.Id != QuestId),
                    updatedQuest,
                ]),
                Weathers = savedFolder.Snapshot.Definitions.Weathers,
                LootTables = savedFolder.Snapshot.Definitions.LootTables,
                Banks = savedFolder.Snapshot.Definitions.Banks,
                CraftingStations = savedFolder.Snapshot.Definitions.CraftingStations,
                Recipes = savedFolder.Snapshot.Definitions.Recipes,
                GatheringSpots = savedFolder.Snapshot.Definitions.GatheringSpots,
                Professions = savedFolder.Snapshot.Definitions.Professions,
                VisualEffects = savedFolder.Snapshot.Definitions.VisualEffects,
            }.With(savedFolder.Snapshot.Definitions.Get<CutsceneDefinition>()));

        var rewritten = savedFolder.Save(updated);

        Assert.Contains(dialogueFile, rewritten);
        Assert.Contains(questFile, rewritten);
        var reloaded = EditorProjects.Open(_game).Snapshot;
        var editedDialogue = Assert.Single(
            reloaded.Definitions.Get<DialogueDefinition>().Items,
            candidate => candidate.Id == DialogueId);
        Assert.Equal("start", editedDialogue.Nodes[0].Choices[0].Next);
        var editedQuest = Assert.Single(
            reloaded.Definitions.Get<QuestDefinition>().Items,
            candidate => candidate.Id == QuestId);
        Assert.Equal(40, editedQuest.Experience);
        Assert.Equal(
            DialogueId,
            Assert.Single(reloaded.Definitions.Npcs.Items, candidate => candidate.Id == originalNpc.Id).Conversation);
    }

    private static ContentSnapshot WithDefinitions(ContentSnapshot snapshot, DefinitionSet definitions) =>
        new(
            snapshot.Revision,
            snapshot.SchemaVersion,
            definitions with
            {
                Stats = snapshot.Definitions.Stats,
                Vitals = snapshot.Definitions.Vitals,
                EquipmentSlots = snapshot.Definitions.EquipmentSlots,
                ItemCategories = snapshot.Definitions.ItemCategories,
                DamageTypes = snapshot.Definitions.DamageTypes,
                Rarities = snapshot.Definitions.Rarities,
                Statuses = snapshot.Definitions.Statuses,
                Areas = snapshot.Definitions.Areas,
                Spells = snapshot.Definitions.Spells,
                Summons = snapshot.Definitions.Summons,
                Events = snapshot.Definitions.Events,
            },
            snapshot.Maps,
            snapshot.Assets,
            snapshot.Rules,
            snapshot.Localization);
}
