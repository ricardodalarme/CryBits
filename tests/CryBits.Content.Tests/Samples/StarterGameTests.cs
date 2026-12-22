using CryBits.Content.Cli.Services;
using CryBits.Content.Definitions;
using CryBits.Content.Format.Reading;
using CryBits.Content.Compiler;
using CryBits.Content.Catalogs;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Samples;

public sealed class StarterGameTests
{
    [Fact]
    public void The_starter_game_builds_with_the_content_cli_into_a_playable_world()
    {
        var sample = SampleRoot();
        var output = Directory.CreateTempSubdirectory("crybits-starter-").FullName;
        try
        {
            var outcome = new ContentBuildService().Build(
                sample,
                ContentBuildService.DefaultAssetRoot(sample),
                output,
                default);

            Assert.Empty(outcome.Diagnostics);
            Assert.True(outcome.Success);
            var bundle = Path.Combine(output, ContentBuildService.GameBundleFileName);
            var read = ContentBundleSnapshotReader.Read(
                File.ReadAllBytes(bundle),
                ContentSchemaIdentity.Compute(ContentSchemaVersion.Current));
            var game = read.Snapshot!;

            Assert.Equal(2, game.Maps.Count);
            Assert.All(game.Maps.Items, map => Assert.NotEmpty(map.Definition.Warps));
            Assert.Single(game.Definitions.Classes.Items);
            Assert.Equal(6, game.Definitions.Items.Items.Count);
            Assert.Single(game.Definitions.Shops.Items);
            Assert.Single(game.Definitions.Npcs.Items, npc => npc.Behavior == NpcBehavior.Aggressive);
            Assert.Single(game.Definitions.Npcs.Items, npc => npc.Shop is not null);
            Assert.Equal(["en", "pt-BR"], game.Localization.SortedLocales);
            Assert.All(
                game.Localization.SortedLocales,
                locale => Assert.Equal(
                    game.Localization.Locales["en"].EntriesSortedByKey.Length,
                    game.Localization.Locales[locale].EntriesSortedByKey.Length));
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    [Fact]
    public void Every_starter_game_image_has_a_recorded_source()
    {
        var sample = SampleRoot();
        var recorded = File.ReadAllText(Path.Combine(sample, "ASSETS.md"));

        Assert.All(
            Directory.EnumerateFiles(Path.Combine(sample, "assets"), "*", SearchOption.AllDirectories)
                .Where(static file => !Path.GetFileName(file).StartsWith('.')),
            file => Assert.Contains(Path.GetRelativePath(sample, file).Replace('\\', '/'), recorded, StringComparison.Ordinal));
    }

    private static string SampleRoot()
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
