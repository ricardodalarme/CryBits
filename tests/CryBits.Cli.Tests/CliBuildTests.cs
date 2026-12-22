using CryBits.Cli.Services;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline.Tests.Compiler;

/// <summary>Verifies the CLI's validate and build paths and exit codes.</summary>
public sealed class CliBuildTests
{
    private static readonly ContentRevision Revision = new(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"));

    [Fact]
    public void Validate_and_build_are_deterministic()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var output = Directory.CreateTempSubdirectory("crybits-cli-").FullName;
        try
        {
            var service = new ContentBuildService();

            var valid = service.Validate(workspace.AuthoringRoot, workspace.AssetRoot, Revision);
            Assert.True(valid.Success);
            Assert.Equal(0, valid.ExitCode);
            Assert.Null(valid.BundlePath);

            var first = service.Build(workspace.AuthoringRoot, workspace.AssetRoot, Path.Combine(output, "first.cbz"), Revision);
            var second = service.Build(workspace.AuthoringRoot, workspace.AssetRoot, Path.Combine(output, "second.cbz"), Revision);

            Assert.Equal(0, first.ExitCode);
            Assert.Equal(first.BundleHash, second.BundleHash);
            Assert.Equal(File.ReadAllBytes(first.BundlePath!), File.ReadAllBytes(second.BundlePath!));
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    [Fact]
    public void Missing_authoring_root_fails_validation_and_build()
    {
        var service = new ContentBuildService();
        var missing = Path.Combine(Path.GetTempPath(), "crybits-missing-" + Path.GetRandomFileName());

        var validate = service.Validate(missing, missing, ContentRevision.Empty);
        Assert.Equal(1, validate.ExitCode);
        Assert.True(ContentBuildService.HasErrors(validate.Diagnostics));

        var build = service.Build(missing, missing, Path.Combine(missing, "out.cbz"), ContentRevision.Empty);
        Assert.Equal(1, build.ExitCode);
    }

    [Fact]
    public void Build_copies_module_assemblies_and_definitions_into_the_game_folder()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var output = Directory.CreateTempSubdirectory("crybits-cli-modules-").FullName;
        var modules = Directory.CreateTempSubdirectory("crybits-cli-module-source-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(modules, "Example.Module.dll"), "assembly");
            var definitions = Directory.CreateDirectory(Path.Combine(modules, "definitions", "mygame.ore")).FullName;
            File.WriteAllText(Path.Combine(definitions, "copper.json"), "{}");

            var outcome = new ContentBuildService().Build(
                workspace.AuthoringRoot,
                workspace.AssetRoot,
                output,
                Revision,
                modules);

            Assert.True(outcome.Success);
            Assert.Equal(
                "assembly",
                File.ReadAllText(Path.Combine(output, "modules", "Example.Module.dll")));
            Assert.Equal(
                "{}",
                File.ReadAllText(Path.Combine(output, "definitions", "mygame.ore", "copper.json")));
        }
        finally
        {
            Directory.Delete(output, recursive: true);
            Directory.Delete(modules, recursive: true);
        }
    }
}
