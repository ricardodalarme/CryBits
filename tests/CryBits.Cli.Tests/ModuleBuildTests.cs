using CryBits.Cli.Services;
using CryBits.Content;
using CryBits.Content.Catalogs;
using CryBits.Content.Reading;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using Mining.Server;
using Mining.Shared;

namespace CryBits.Cli.Tests;

/// <summary>Builds the starter game with its sample module, the way the module's README does.</summary>
public sealed class ModuleBuildTests
{
    [Fact]
    public void The_starter_game_built_with_the_mining_module_holds_the_knockback_hammer()
    {
        var sample = Path.Combine(FindRoot(), "samples", "StarterGame");
        var modules = Directory.CreateTempSubdirectory("crybits-mining-modules-").FullName;
        var game = Directory.CreateTempSubdirectory("crybits-mining-game-").FullName;
        try
        {
            var content = Path.Combine(sample, "modules", "MiningModule", "content");
            foreach (var file in Directory.GetFiles(content, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(modules, Path.GetRelativePath(content, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }

            foreach (var assembly in new[] { typeof(MiningShared).Assembly, typeof(MiningServer).Assembly })
            {
                File.Copy(assembly.Location, Path.Combine(modules, Path.GetFileName(assembly.Location)));
            }

            var outcome = new ContentBuildService().Build(
                sample,
                ContentBuildService.DefaultAssetRoot(sample),
                game,
                ContentRevision.New(),
                modules);

            Assert.True(outcome.Success, string.Join('\n', outcome.Diagnostics.Select(d => d.Message)));
            var effects = ModuleFolder.LoadEffects(game);
            var read = ContentBundleSnapshotReader.Read(
                File.ReadAllBytes(outcome.BundlePath!),
                ContentSchemaIdentity.Compute(ContentSchemaVersion.Current),
                effects: effects);
            Assert.True(read.Success, read.Error?.Message);
            Assert.True(read.Snapshot!.Definitions.Items.TryGet(MiningContent.KnockbackHammer, out var hammer));
            Assert.Equal(new KnockbackEffect(2), Assert.Single(hammer.Effects));
            Assert.True(File.Exists(Path.Combine(game, "definitions", "mygame.ore", "copper.json")));
        }
        finally
        {
            Directory.Delete(modules, recursive: true);
            Directory.Delete(game, recursive: true);
        }
    }

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "CryBits.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }
}
