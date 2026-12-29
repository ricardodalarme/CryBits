using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline;
using CryBits.Content.Reading;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Registration;

namespace CryBits.Client.Tests;

/// <summary>The starter game ships a reachable conversation and a quest with a reward.</summary>
public sealed class StarterGameContentTests
{
    private static readonly ContentId<NpcDefinition> Merchant = new(Guid.Parse("e77052b0-c925-54fd-87be-79aedd54bb49"));

    private static readonly ContentId<NpcDefinition> Elder = new(Guid.Parse("c560ecb7-bc28-5210-bf82-93bd84d66344"));

    private static readonly ContentId<NpcDefinition> Spider = new(Guid.Parse("c9975f13-c050-5439-b633-fe449273a971"));

    private static readonly ContentId<QuestDefinition> SpiderQuest = new(
        Guid.Parse("c0de0000-0000-4000-8000-000000000001")
    );

    [Fact]
    public void Starter_game_compiles_with_a_merchant_conversation_and_a_spider_quest()
    {
        var sample = SampleRoot();
        var output = Directory.CreateTempSubdirectory("crybits-client-starter-").FullName;
        try
        {
            var result = ContentCompiler.Compile(
                new ContentCompileRequest(
                    sample,
                    Path.Combine(sample, "assets"),
                    ContentRevision.New(),
                    ContentSchemaVersion.Current,
                    Strict: true,
                    Path.Combine(output, "content.cbz"),
                    Effects: RpgShared.Model.Effects
                )
            );

            Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));
            Assert.Empty(result.Diagnostics);

            var read = ContentBundleSnapshotReader.Read(
                File.ReadAllBytes(Path.Combine(output, "content.cbz")),
                ContentSchemaIdentity.Compute(ContentSchemaVersion.Current)
            );
            Assert.True(read.Success);
            var game = read.Snapshot!;

            Assert.Equal(2, game.Definitions.Get<DialogueDefinition>().Count);
            Assert.True(game.Definitions.Npcs.TryGet(Merchant, out var merchant));
            Assert.NotNull(merchant!.Conversation);
            Assert.True(game.Definitions.Get<DialogueDefinition>().TryGet(merchant.Conversation!.Value, out var shop));
            Assert.Equal(
                ["start", "bridge_thanks", "bridge_done", "ring"],
                shop!.Nodes.Select(static node => node.Key)
            );
            Assert.Equal(6, shop.Nodes[0].Choices.Length);
            Assert.True(shop.Nodes[0].Choices[0].OpensShop);
            Assert.Equal("ring", shop.Nodes[0].Choices[1].Next);

            Assert.True(game.Definitions.Npcs.TryGet(Elder, out var elder));
            Assert.NotNull(elder!.Conversation);
            Assert.True(
                game.Definitions.Get<DialogueDefinition>().TryGet(elder.Conversation!.Value, out var questDialogue)
            );
            Assert.Contains(questDialogue!.Nodes.SelectMany(static node => node.Choices), static choice =>
                choice.StartsQuest == SpiderQuest
            );
            Assert.Contains(questDialogue.Nodes.SelectMany(static node => node.Choices), static choice =>
                choice.FinishesQuest == SpiderQuest
            );

            Assert.True(game.Definitions.Get<QuestDefinition>().TryGet(SpiderQuest, out var quest));
            var objective = Assert.Single(quest!.Objectives);
            Assert.Equal(Spider, objective.Kill);
            Assert.Equal(3, objective.Count);
            Assert.Equal(60, quest.Experience);
            var reward = Assert.Single(quest.Rewards);
            Assert.Equal(
                new ContentId<ItemDefinition>(Guid.Parse("eb9883e0-b5f6-586e-b297-8ea1b7ebb2e3")),
                reward.Item
            );
            Assert.Equal(30, reward.Amount);

            Assert.True(game.Localization.HasKey(new LocalizationKey("quest.spiders.name")));
            Assert.True(game.Localization.HasKey(new LocalizationKey("dialogue.shopkeeper.start")));
            Assert.True(game.Localization.HasKey(new LocalizationKey("dialogue.elder.offer")));

            Assert.All(game.Definitions.Classes.Items, static characterClass =>
            {
                Assert.True(
                    characterClass.Looks.Length >= 2,
                    $"{characterClass.Name.Value} should offer at least two looks."
                );
                Assert.All(characterClass.Looks, static look => Assert.NotEmpty(look.Layers));
            });
            Assert.True(game.Localization.HasKey(new LocalizationKey("look.knight.ember.name")));

            var sword = game.Definitions.Items.Get(
                new ContentId<ItemDefinition>(Guid.Parse("0b1de99b-9414-59df-a0c0-9fbb9833456c"))
            );
            Assert.NotNull(sword.Appearance);
            Assert.Equal(LookLayerRole.Weapon, Assert.Single(sword.Appearance!.AddLayers).Role);
            var helmet = game.Definitions.Items.Get(
                new ContentId<ItemDefinition>(Guid.Parse("d06bf496-4ac8-573d-9ff6-e8b71eee1afc"))
            );
            Assert.NotNull(helmet.Appearance);
            Assert.Contains(LookLayerRole.Hair, helmet.Appearance!.HideRoles);
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    internal static ContentSnapshot LoadSample()
    {
        var sample = SampleRoot();
        var output = Directory.CreateTempSubdirectory("crybits-client-sample-").FullName;
        try
        {
            var bundle = Path.Combine(output, "content.cbz");
            var result = ContentCompiler.Compile(
                new ContentCompileRequest(
                    sample,
                    Path.Combine(sample, "assets"),
                    ContentRevision.New(),
                    ContentSchemaVersion.Current,
                    Strict: true,
                    bundle,
                    Effects: RpgShared.Model.Effects
                )
            );
            Assert.True(result.Success);
            return ContentBundleSnapshotReader
                .Read(File.ReadAllBytes(bundle), ContentSchemaIdentity.Compute(ContentSchemaVersion.Current))
                .Snapshot!;
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    internal static string SampleRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var candidate = Path.Combine(folder.FullName, "samples", "StarterGame");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("samples/StarterGame was not found above the test output.");
    }
}
