using CryBits.Cli.Services;
using CryBits.Content.Catalogs;
using CryBits.Content.Reading;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Registration;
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
            StageMiningModule(sample, modules);

            var outcome = new ContentBuildService().Build(
                sample,
                ContentBuildService.DefaultAssetRoot(sample),
                game,
                ContentRevision.New(),
                modules
            );

            Assert.True(outcome.Success, string.Join('\n', outcome.Diagnostics.Select(d => d.Message)));
            var effects = ModuleFolder.LoadContent(game, new RpgShared()).Effects;
            var read = ContentBundleSnapshotReader.Read(
                File.ReadAllBytes(outcome.BundlePath!),
                ContentSchemaIdentity.Compute(ContentSchemaVersion.Current),
                effects: effects
            );
            Assert.True(read.Success, read.Error?.Message);
            Assert.True(read.Snapshot!.Definitions.Items.TryGet(MiningContent.KnockbackHammer, out var hammer));
            Assert.Equal(new KnockbackEffect(2), Assert.Single(hammer.Effects));

            // The ores travel inside the bundle: the game folder needs no loose definition files.
            Assert.False(Directory.Exists(Path.Combine(game, "definitions")));
            var model = new GameBuilder().Add<RpgShared>().Add<MiningShared>().Build();
            var ores = model.LoadDefinitions(game, read.Snapshot.Definitions).Get<OreDefinition>();
            Assert.Equal(2, ores.Count);

            // A game whose module was left out refuses the content instead of dropping the ores.
            var engine = new GameBuilder().Add<RpgShared>().Build();
            var error = Assert.Throws<ModuleException>(() => engine.LoadDefinitions(game, read.Snapshot.Definitions));
            Assert.Contains("definitions/mygame.ore/copper.json", error.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(modules, recursive: true);
            Directory.Delete(game, recursive: true);
        }
    }

    [Theory]
    [InlineData("\"drop\": \"0198f2d4-0000-7000-8000-00000000dead\"", "field 'drop'")]
    [InlineData("\"experience\": 0", "field 'experience'")]
    [InlineData("\"experiense\": 5", "experiense")]
    public void Build_refuses_a_broken_module_definition_and_names_the_file_and_field(string field, string named)
    {
        var sample = Path.Combine(FindRoot(), "samples", "StarterGame");
        var modules = Directory.CreateTempSubdirectory("crybits-mining-modules-").FullName;
        var game = Directory.CreateTempSubdirectory("crybits-mining-game-").FullName;
        try
        {
            StageMiningModule(sample, modules);
            File.WriteAllText(
                Path.Combine(modules, "definitions", "mygame.ore", "copper.json"),
                $$"""{ "id": "0198f2d4-6c1a-7b3e-9d20-5a1c2e3f4a5b", "name": "ore.copper.name", "experience": 25, {{field}} }"""
            );

            var outcome = new ContentBuildService().Build(
                sample,
                ContentBuildService.DefaultAssetRoot(sample),
                game,
                ContentRevision.New(),
                modules
            );

            Assert.Equal(1, outcome.ExitCode);
            Assert.False(File.Exists(Path.Combine(game, ContentBuildService.GameBundleFileName)));
            Assert.Contains(outcome.Diagnostics, diagnostic =>
                diagnostic.Message.Contains("definitions/mygame.ore/copper.json", StringComparison.Ordinal)
                && diagnostic.Message.Contains(named, StringComparison.Ordinal)
            );
        }
        finally
        {
            Directory.Delete(modules, recursive: true);
            Directory.Delete(game, recursive: true);
        }
    }

    [Fact]
    public void Validate_refuses_a_definition_folder_no_module_reads()
    {
        var sample = Path.Combine(FindRoot(), "samples", "StarterGame");
        var project = Directory.CreateTempSubdirectory("crybits-typo-project-").FullName;
        try
        {
            foreach (var file in Directory.EnumerateFiles(sample, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(sample, file);
                if (
                    Path.GetFileName(file).StartsWith(".crybits-probe-", StringComparison.Ordinal)
                    || relative.StartsWith("modules", StringComparison.Ordinal)
                )
                {
                    continue;
                }

                var target = Path.Combine(project, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                try
                {
                    File.Copy(file, target);
                }
                catch (FileNotFoundException)
                {
                    // Another test's content build probes folder identity with a short-lived marker file.
                }
            }

            var folder = Directory.CreateDirectory(Path.Combine(project, "definitions", "mygame.ores")).FullName;
            File.WriteAllText(Path.Combine(folder, "tin.json"), "{}");

            var outcome = new ContentBuildService().Validate(
                project,
                ContentBuildService.DefaultAssetRoot(project),
                ContentRevision.Empty
            );

            Assert.False(outcome.Success);
            Assert.Contains(outcome.Diagnostics, diagnostic =>
                diagnostic.Message.Contains("definitions/mygame.ores", StringComparison.Ordinal)
            );
        }
        finally
        {
            Directory.Delete(project, recursive: true);
        }
    }

    private static void StageMiningModule(string sample, string modules)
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
