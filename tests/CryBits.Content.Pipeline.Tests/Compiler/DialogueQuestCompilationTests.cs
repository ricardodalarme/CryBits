using System.Text.Json.Nodes;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Content.Reading;
using CryBits.Core.Diagnostics;

namespace CryBits.Content.Pipeline.Tests.Compiler;

/// <summary>Compiles authored dialogues and quests and checks the diagnostics for broken references.</summary>
public sealed class DialogueQuestCompilationTests
{
    private static readonly Guid DialogueId = Guid.Parse("d1000000-0000-4000-8000-000000000001");
    private static readonly Guid QuestId = Guid.Parse("e1000000-0000-4000-8000-000000000002");
    private static readonly Guid OtherQuestId = Guid.Parse("e1000000-0000-4000-8000-000000000003");

    /// <summary>Authored dialogues and quests compile and round-trip through the bundle reader.</summary>
    [Fact]
    public void Dialogues_and_quests_compile_and_round_trip()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
        {
            var definitions = JsonNode.Parse(files.Authoring[CompilerTestWorkspace.DefinitionsPath])!.AsObject();
            definitions["dialogues"] = JsonNode.Parse(ValidDialogue())!;
            definitions["quests"] = JsonNode.Parse(ValidQuests())!;
            definitions["npcs"]![0]!.AsObject()["conversation"] = DialogueId.ToString("D");
            files.Authoring[CompilerTestWorkspace.DefinitionsPath] = definitions.ToJsonString();
            AddLocalizationKeys(files);
        });

        var (bytes, result) = workspace.CompileToBytes();
        var decoded = ContentBundleSnapshotReader.Read(bytes, result.SchemaHash);

        Assert.True(decoded.Success, decoded.Error?.Message);
        var definitionsRead = decoded.Snapshot!.Definitions;

        var dialogue = Assert.Single(definitionsRead.Get<DialogueDefinition>().Items);
        Assert.Equal(DialogueId, dialogue.Id.Value);
        Assert.Equal(2, dialogue.Nodes.Length);

        var start = dialogue.Nodes[0];
        Assert.Equal("start", start.Key);
        Assert.Equal("dialogue.test.greeting", start.Text.Value);
        Assert.Equal(2, start.Choices.Length);
        Assert.Equal("thanks", start.Choices[0].Next);
        Assert.Equal(QuestId, start.Choices[0].StartsQuest?.Value);
        Assert.Null(start.Choices[1].Next);
        Assert.True(start.Choices[1].OpensShop);
        Assert.Equal("dialogue.test.thanks", start.Choices[1].LockedText.Value);
        Assert.True(start.Choices[0].LockedText.IsEmpty);

        var thanks = dialogue.Nodes[1];
        Assert.Equal("thanks", thanks.Key);
        Assert.Equal("dialogue.test.thanks", thanks.Text.Value);
        Assert.Equal(QuestState.Active, thanks.When.Is);
        Assert.Equal(QuestId, thanks.When.Quest?.Value);
        Assert.Equal(1, thanks.When.MinLevel);
        Assert.Equal(QuestId, Assert.Single(thanks.Choices).FinishesQuest?.Value);

        Assert.Equal(2, definitionsRead.Get<QuestDefinition>().Count);
        var quest = definitionsRead.Get<QuestDefinition>().Get(new Core.Ids.ContentId<QuestDefinition>(QuestId));
        Assert.Equal(QuestId, quest.Id.Value);
        Assert.Equal("quest.test.name", quest.Name.Value);
        Assert.Equal("quest.test.description", quest.Description?.Value);
        Assert.Equal(2, quest.MinLevel);
        Assert.Equal(OtherQuestId, quest.Requires?.Value);
        Assert.Equal(2, quest.Objectives.Length);
        Assert.Equal(
            new QuestObjective(new Core.Ids.ContentId<NpcDefinition>(CompilerTestWorkspace.NpcId), null, 2),
            quest.Objectives[0]
        );
        Assert.Equal(
            new QuestObjective(null, new Core.Ids.ContentId<ItemDefinition>(CompilerTestWorkspace.ItemId), 1),
            quest.Objectives[1]
        );
        Assert.Equal(30, quest.Experience);
        Assert.Equal(
            new ItemStackDefinition(new Core.Ids.ContentId<ItemDefinition>(CompilerTestWorkspace.ItemId), 1),
            Assert.Single(quest.Rewards)
        );

        var npc = Assert.Single(definitionsRead.Npcs.Items);
        Assert.Equal(DialogueId, npc.Conversation?.Value);
    }

    /// <summary>A malformed reference field names the authoring file, the entry path, and the field.</summary>
    [Fact]
    public void Malformed_dialogue_choice_reference_names_file_and_field()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
        {
            var definitions = JsonNode.Parse(files.Authoring[CompilerTestWorkspace.DefinitionsPath])!.AsObject();
            definitions["dialogues"] = JsonNode.Parse(
                $$"""
                [
                  {
                    "id": "{{DialogueId}}",
                    "nodes": [
                      {
                        "key": "start",
                        "text": "npc.slime.dialogue",
                        "choices": [
                          { "text": "npc.slime.dialogue", "startsQuest": "not-a-guid" }
                        ]
                      }
                    ]
                  }
                ]
                """
            )!;
            files.Authoring[CompilerTestWorkspace.DefinitionsPath] = definitions.ToJsonString();
        });

        var result = workspace.Compile();

        Assert.False(result.Success);
        var diagnostic = Assert.Single(result.Diagnostics, static candidate =>
            candidate.Code == CompileDiagnosticCodes.InvalidId
        );
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Contains("definitions/dialogues/core.json", diagnostic.Source, StringComparison.Ordinal);
        Assert.Contains("dialogues[0]", diagnostic.Source, StringComparison.Ordinal);
        Assert.Contains("nodes[0]", diagnostic.Source, StringComparison.Ordinal);
        Assert.Contains("choices[0]", diagnostic.Source, StringComparison.Ordinal);
        Assert.Contains("startsQuest", diagnostic.Message, StringComparison.Ordinal);
    }

    /// <summary>A malformed quest objective field names the authoring file, the entry path, and the field.</summary>
    [Fact]
    public void Malformed_quest_objective_reference_names_file_and_field()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
        {
            var definitions = JsonNode.Parse(files.Authoring[CompilerTestWorkspace.DefinitionsPath])!.AsObject();
            definitions["quests"] = JsonNode.Parse(
                $$"""
                [
                  {
                    "id": "{{QuestId}}",
                    "name": "npc.slime.dialogue",
                    "objectives": [
                      { "kill": "not-a-guid", "count": 1 }
                    ]
                  }
                ]
                """
            )!;
            files.Authoring[CompilerTestWorkspace.DefinitionsPath] = definitions.ToJsonString();
        });

        var result = workspace.Compile();

        Assert.False(result.Success);
        var diagnostic = Assert.Single(result.Diagnostics, static candidate =>
            candidate.Code == CompileDiagnosticCodes.InvalidId
        );
        Assert.Contains("definitions/quests/core.json", diagnostic.Source, StringComparison.Ordinal);
        Assert.Contains("quests[0]", diagnostic.Source, StringComparison.Ordinal);
        Assert.Contains("objectives[0]", diagnostic.Source, StringComparison.Ordinal);
        Assert.Contains("kill", diagnostic.Message, StringComparison.Ordinal);
    }

    /// <summary>A broken NPC conversation names the NPC field and the missing dialogue.</summary>
    [Fact]
    public void Broken_npc_conversation_reference_is_reported()
    {
        var missing = Guid.Parse("ffffffff-0000-4000-8000-000000000099");
        using var workspace = CompilerTestWorkspace.Create(files =>
        {
            var definitions = JsonNode.Parse(files.Authoring[CompilerTestWorkspace.DefinitionsPath])!.AsObject();
            definitions["npcs"]![0]!.AsObject()["conversation"] = missing.ToString("D");
            files.Authoring[CompilerTestWorkspace.DefinitionsPath] = definitions.ToJsonString();
        });

        var result = workspace.Compile();

        Assert.False(result.Success);
        var diagnostic = Assert.Single(result.Diagnostics, static candidate =>
            candidate.Code == "content.reference.missing-dialogue"
        );
        Assert.Equal(FormattableString.Invariant($"npc/{CompilerTestWorkspace.NpcId:D}"), diagnostic.Source);
        Assert.Contains("conversation", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains(missing.ToString("D"), diagnostic.Message, StringComparison.Ordinal);
    }

    /// <summary>A dialogue that starts or finishes a missing quest names the dialogue field.</summary>
    [Fact]
    public void Broken_dialogue_quest_references_are_reported()
    {
        var missing = Guid.Parse("ffffffff-0000-4000-8000-000000000098");
        using var workspace = CompilerTestWorkspace.Create(files =>
        {
            var definitions = JsonNode.Parse(files.Authoring[CompilerTestWorkspace.DefinitionsPath])!.AsObject();
            definitions["dialogues"] = JsonNode.Parse(
                $$"""
                [
                  {
                    "id": "{{DialogueId}}",
                    "nodes": [
                      {
                        "key": "start",
                        "text": "npc.slime.dialogue",
                        "choices": [
                          {
                            "text": "npc.slime.dialogue",
                            "startsQuest": "{{missing}}",
                            "finishesQuest": "{{missing}}"
                          }
                        ]
                      }
                    ]
                  }
                ]
                """
            )!;
            files.Authoring[CompilerTestWorkspace.DefinitionsPath] = definitions.ToJsonString();
        });

        var result = workspace.Compile();

        Assert.False(result.Success);
        var diagnostics = result
            .Diagnostics.Where(static candidate => candidate.Code == "content.reference.missing-quest")
            .ToArray();
        Assert.Equal(2, diagnostics.Length);
        Assert.All(diagnostics, diagnostic =>
        {
            Assert.Equal(FormattableString.Invariant($"dialogue/{DialogueId:D}"), diagnostic.Source);
        });
        Assert.Contains(diagnostics, static diagnostic =>
            diagnostic.Message.Contains("startsQuest", StringComparison.Ordinal)
        );
        Assert.Contains(diagnostics, static diagnostic =>
            diagnostic.Message.Contains("finishesQuest", StringComparison.Ordinal)
        );
    }

    /// <summary>A quest that names a missing prerequisite, objective target, or reward is reported.</summary>
    [Fact]
    public void Broken_quest_references_are_reported()
    {
        var missing = Guid.Parse("ffffffff-0000-4000-8000-000000000097");
        using var workspace = CompilerTestWorkspace.Create(files =>
        {
            var definitions = JsonNode.Parse(files.Authoring[CompilerTestWorkspace.DefinitionsPath])!.AsObject();
            definitions["quests"] = JsonNode.Parse(
                $$"""
                [
                  {
                    "id": "{{QuestId}}",
                    "name": "npc.slime.dialogue",
                    "requires": "{{missing}}",
                    "objectives": [
                      { "kill": "{{missing}}", "count": 1 },
                      { "item": "{{missing}}", "count": 1 }
                    ],
                    "rewards": [ { "item": "{{missing}}", "amount": 1 } ]
                  }
                ]
                """
            )!;
            files.Authoring[CompilerTestWorkspace.DefinitionsPath] = definitions.ToJsonString();
        });

        var result = workspace.Compile();

        Assert.False(result.Success);
        var questSource = FormattableString.Invariant($"quest/{QuestId:D}");
        Assert.Contains(result.Diagnostics, diagnostic =>
            diagnostic.Code == "content.reference.missing-npc"
            && diagnostic.Source == questSource
            && diagnostic.Message.Contains("kill", StringComparison.Ordinal)
        );
        Assert.Contains(result.Diagnostics, diagnostic =>
            diagnostic.Code == "content.reference.missing-item"
            && diagnostic.Source == questSource
            && diagnostic.Message.Contains("item", StringComparison.Ordinal)
        );
        Assert.Contains(result.Diagnostics, diagnostic =>
            diagnostic.Code == "content.reference.missing-item"
            && diagnostic.Source == questSource
            && diagnostic.Message.Contains("rewards", StringComparison.Ordinal)
        );
        Assert.Contains(result.Diagnostics, diagnostic =>
            diagnostic.Code == "content.reference.missing-quest"
            && diagnostic.Source == questSource
            && diagnostic.Message.Contains("requires", StringComparison.Ordinal)
        );
    }

    private static string ValidDialogue() => $$"""
        [
          {
            "id": "{{DialogueId}}",
            "nodes": [
              {
                "key": "start",
                "text": "dialogue.test.greeting",
                "choices": [
                  {
                    "text": "dialogue.test.accept",
                    "next": "thanks",
                    "startsQuest": "{{QuestId}}"
                  },
                  {
                    "text": "dialogue.test.leave",
                    "opensShop": true, "lockedText": "dialogue.test.thanks"
                  }
                ]
              },
              {
                "key": "thanks",
                "text": "dialogue.test.thanks",
                "when": {
                  "quest": "{{QuestId}}",
                  "is": "active",
                  "minLevel": 1
                },
                "choices": [
                  {
                    "text": "dialogue.test.done",
                    "finishesQuest": "{{QuestId}}"
                  }
                ]
              }
            ]
          }
        ]
        """;

    private static string ValidQuests() => $$"""
        [
          {
            "id": "{{OtherQuestId}}",
            "name": "quest.test.name",
            "description": "quest.test.description",
            "minLevel": 2,
            "objectives": [
              { "kill": "{{CompilerTestWorkspace.NpcId:D}}", "count": 1 }
            ],
            "experience": 10
          },
          {
            "id": "{{QuestId}}",
            "name": "quest.test.name",
            "description": "quest.test.description",
            "minLevel": 2,
            "requires": "{{OtherQuestId}}",
            "objectives": [
              { "kill": "{{CompilerTestWorkspace.NpcId:D}}", "count": 2 },
              { "item": "{{CompilerTestWorkspace.ItemId:D}}", "count": 1 }
            ],
            "experience": 30,
            "rewards": [
              { "item": "{{CompilerTestWorkspace.ItemId:D}}", "amount": 1 }
            ]
          }
        ]
        """;

    private static void AddLocalizationKeys(WorkspaceFiles files)
    {
        var localization = JsonNode.Parse(files.Authoring[CompilerTestWorkspace.LocalizationPath])!.AsObject();
        var entries = localization["entries"]!.AsObject();
        entries["dialogue.test.greeting"] = "Well met.";
        entries["dialogue.test.accept"] = "I will help.";
        entries["dialogue.test.leave"] = "Goodbye.";
        entries["dialogue.test.thanks"] = "Thank you.";
        entries["dialogue.test.done"] = "Here is the reward.";
        entries["quest.test.name"] = "The Test Quest";
        entries["quest.test.description"] = "A quest for the compiler test.";
        files.Authoring[CompilerTestWorkspace.LocalizationPath] = localization.ToJsonString();
    }
}
