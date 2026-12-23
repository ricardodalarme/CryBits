using CryBits.Cli.Services;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline.Tests.Compiler;

/// <summary>Verifies the CLI's validate and build paths and exit codes.</summary>
public sealed class CliBuildTests
{
    private static readonly ContentRevision Revision = new(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"));

    // Any real assemblies that hold no module: the build loads module DLLs to learn their effects.
    private static string FirstAssembly => typeof(ContentRevision).Assembly.Location;

    private static string SecondAssembly => typeof(ContentBuildService).Assembly.Location;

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
            File.Copy(FirstAssembly, Path.Combine(modules, "Example.Module.dll"));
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
                File.ReadAllBytes(FirstAssembly),
                File.ReadAllBytes(Path.Combine(output, "modules", "Example.Module.dll")));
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

    [Fact]
    public void Build_replaces_what_an_earlier_build_copied_and_copies_only_json_definitions()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var output = Directory.CreateTempSubdirectory("crybits-cli-modules-stale-").FullName;
        var modules = Directory.CreateTempSubdirectory("crybits-cli-module-source-").FullName;
        try
        {
            File.Copy(FirstAssembly, Path.Combine(modules, "Example.Module.dll"));
            File.Copy(SecondAssembly, Path.Combine(modules, "Stale.dll"));
            var definitions = Directory.CreateDirectory(Path.Combine(modules, "definitions", "mygame.ore")).FullName;
            File.WriteAllText(Path.Combine(definitions, "stale.json"), "{}");
            var service = new ContentBuildService();
            Assert.True(service.Build(workspace.AuthoringRoot, workspace.AssetRoot, output, Revision, modules).Success);

            File.Delete(Path.Combine(modules, "Stale.dll"));
            File.Delete(Path.Combine(definitions, "stale.json"));
            File.Copy(SecondAssembly, Path.Combine(modules, "Example.Module.dll"), overwrite: true);
            File.WriteAllText(Path.Combine(definitions, "copper.json"), "{}");
            File.WriteAllText(Path.Combine(definitions, "notes.txt"), "ignored");
            var nested = Directory.CreateDirectory(Path.Combine(definitions, "nested")).FullName;
            File.WriteAllText(Path.Combine(nested, "iron.json"), "{}");

            var outcome = service.Build(workspace.AuthoringRoot, workspace.AssetRoot, output, Revision, modules);

            Assert.True(outcome.Success);
            Assert.False(File.Exists(Path.Combine(output, "modules", "Stale.dll")));
            Assert.False(File.Exists(Path.Combine(output, "definitions", "mygame.ore", "stale.json")));
            Assert.False(File.Exists(Path.Combine(output, "definitions", "mygame.ore", "notes.txt")));
            Assert.Equal(
                File.ReadAllBytes(SecondAssembly),
                File.ReadAllBytes(Path.Combine(output, "modules", "Example.Module.dll")));
            Assert.True(File.Exists(Path.Combine(output, "definitions", "mygame.ore", "copper.json")));
            Assert.True(File.Exists(Path.Combine(output, "definitions", "mygame.ore", "nested", "iron.json")));
        }
        finally
        {
            Directory.Delete(output, recursive: true);
            Directory.Delete(modules, recursive: true);
        }
    }

    [Fact]
    public void Build_leaves_files_it_did_not_write_in_the_output_folder()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var output = Directory.CreateTempSubdirectory("crybits-cli-modules-own-").FullName;
        var modules = Directory.CreateTempSubdirectory("crybits-cli-module-source-").FullName;
        try
        {
            var mine = Directory.CreateDirectory(Path.Combine(output, "definitions", "notes")).FullName;
            File.WriteAllText(Path.Combine(mine, "mine.json"), "mine");
            var theirs = Directory.CreateDirectory(Path.Combine(output, "modules")).FullName;
            File.WriteAllText(Path.Combine(theirs, "Hand.Placed.dll"), "mine");
            File.Copy(FirstAssembly, Path.Combine(modules, "Example.Module.dll"));

            var outcome = new ContentBuildService().Build(
                workspace.AuthoringRoot,
                workspace.AssetRoot,
                output,
                Revision,
                modules);

            Assert.True(outcome.Success);
            Assert.Equal("mine", File.ReadAllText(Path.Combine(mine, "mine.json")));
            Assert.Equal("mine", File.ReadAllText(Path.Combine(theirs, "Hand.Placed.dll")));
        }
        finally
        {
            Directory.Delete(output, recursive: true);
            Directory.Delete(modules, recursive: true);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("definitions")]
    [InlineData("definitions/built")]
    public void Build_refuses_an_output_that_overlaps_the_authoring_folder(string relative)
    {
        using var workspace = CompilerTestWorkspace.Create();
        var modules = Directory.CreateTempSubdirectory("crybits-cli-module-source-").FullName;
        try
        {
            var before = Directory.GetFiles(workspace.AuthoringRoot, "*", SearchOption.AllDirectories).Order().ToArray();
            var output = Path.Combine(workspace.AuthoringRoot, relative);

            var outcome = new ContentBuildService().Build(
                workspace.AuthoringRoot,
                workspace.AssetRoot,
                output,
                Revision,
                modules);

            Assert.False(outcome.Success);
            Assert.Contains(outcome.Diagnostics, diagnostic => diagnostic.Code == "cli.output.overlaps");
            Assert.Equal(
                before,
                Directory.GetFiles(workspace.AuthoringRoot, "*", SearchOption.AllDirectories).Order().ToArray());
        }
        finally
        {
            Directory.Delete(modules, recursive: true);
        }
    }

    [Fact]
    public void Missing_modules_folder_returns_a_failed_outcome()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var output = Directory.CreateTempSubdirectory("crybits-cli-modules-missing-").FullName;
        var missing = Path.Combine(output, "no-such-modules");
        try
        {
            var outcome = new ContentBuildService().Build(
                workspace.AuthoringRoot,
                workspace.AssetRoot,
                output,
                Revision,
                missing);

            Assert.False(outcome.Success);
            Assert.Equal(1, outcome.ExitCode);
            Assert.Contains(
                outcome.Diagnostics,
                diagnostic => diagnostic.Code == "cli.modules.missing"
                    && diagnostic.Severity == CryBits.Core.Diagnostics.DiagnosticSeverity.Error);
            Assert.False(Directory.Exists(Path.Combine(output, "modules")));
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }
}
