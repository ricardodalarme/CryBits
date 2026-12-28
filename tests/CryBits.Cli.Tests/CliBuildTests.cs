using System.Diagnostics;
using CryBits.Cli.Services;
using CryBits.Content.Pipeline;
using CryBits.Content.Pipeline.Tests.Compiler;
using CryBits.Core.Ids;

namespace CryBits.Cli.Tests;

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

            var first = service.Build(
                workspace.AuthoringRoot,
                workspace.AssetRoot,
                Path.Combine(output, "first.cbz"),
                Revision
            );
            var second = service.Build(
                workspace.AuthoringRoot,
                workspace.AssetRoot,
                Path.Combine(output, "second.cbz"),
                Revision
            );

            Assert.Equal(0, first.ExitCode);
            Assert.Equal(first.BundleHash, second.BundleHash);
            Assert.Equal(File.ReadAllBytes(first.BundlePath!), File.ReadAllBytes(second.BundlePath!));
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    // A second process has other string hash seeds, so an order taken from a dictionary shows up here.
    [Fact]
    public async Task Two_processes_build_the_same_bytes()
    {
        var ct = TestContext.Current.CancellationToken;
        using var workspace = CompilerTestWorkspace.Create();
        var output = Directory.CreateTempSubdirectory("crybits-cli-processes-").FullName;
        try
        {
            var first = await BuildInANewProcessAsync(workspace, Path.Combine(output, "first"), ct);
            var second = await BuildInANewProcessAsync(workspace, Path.Combine(output, "second"), ct);

            Assert.Equal(first, second);
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    private static async Task<byte[]> BuildInANewProcessAsync(
        CompilerTestWorkspace workspace,
        string output,
        CancellationToken ct
    )
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (
            var argument in new[]
            {
                Path.Combine(AppContext.BaseDirectory, "crybits.dll"),
                "build",
                workspace.AuthoringRoot,
                "--assets",
                workspace.AssetRoot,
                "--output",
                output,
                "--revision",
                Revision.Value.ToString(),
            }
        )
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("The CLI did not start.");
        var text = process.StandardOutput.ReadToEndAsync(ct);
        var error = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        Assert.True(process.ExitCode == 0, await text + await error);
        return await File.ReadAllBytesAsync(Path.Combine(output, "content.cbz"), ct);
    }

    [Fact]
    public void Build_writes_the_exported_interface_binding_names()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var output = Directory.CreateTempSubdirectory("crybits-cli-bindings-").FullName;
        try
        {
            var outcome = new ContentBuildService().Build(
                workspace.AuthoringRoot,
                workspace.AssetRoot,
                output,
                Revision
            );

            Assert.True(outcome.Success);
            var file = Path.Combine(output, "interface-bindings.json");
            Assert.True(File.Exists(file));
            var json = File.ReadAllText(file);
            Assert.Contains("\"player.gold\"", json, StringComparison.Ordinal);
            Assert.Contains("\"rpg.toggle_inventory\"", json, StringComparison.Ordinal);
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
    public void Build_copies_module_assemblies_into_the_game_folder()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var output = Directory.CreateTempSubdirectory("crybits-cli-modules-").FullName;
        var modules = Directory.CreateTempSubdirectory("crybits-cli-module-source-").FullName;
        try
        {
            File.Copy(FirstAssembly, Path.Combine(modules, "Example.Module.dll"));

            var outcome = new ContentBuildService().Build(
                workspace.AuthoringRoot,
                workspace.AssetRoot,
                output,
                Revision,
                modules
            );

            Assert.True(outcome.Success);
            Assert.Equal(
                File.ReadAllBytes(FirstAssembly),
                File.ReadAllBytes(Path.Combine(output, "modules", "Example.Module.dll"))
            );
        }
        finally
        {
            Directory.Delete(output, recursive: true);
            Directory.Delete(modules, recursive: true);
        }
    }

    [Fact]
    public void Build_replaces_what_an_earlier_build_copied()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var output = Directory.CreateTempSubdirectory("crybits-cli-modules-stale-").FullName;
        var modules = Directory.CreateTempSubdirectory("crybits-cli-module-source-").FullName;
        try
        {
            File.Copy(FirstAssembly, Path.Combine(modules, "Example.Module.dll"));
            File.Copy(SecondAssembly, Path.Combine(modules, "Stale.dll"));
            var service = new ContentBuildService();
            Assert.True(service.Build(workspace.AuthoringRoot, workspace.AssetRoot, output, Revision, modules).Success);

            File.Delete(Path.Combine(modules, "Stale.dll"));
            // What a build of an earlier version copied is removed: definitions are in the bundle now.
            var old = Directory.CreateDirectory(Path.Combine(output, "definitions", "mygame.ore")).FullName;
            File.WriteAllText(Path.Combine(old, "stale.json"), "{}");
            File.AppendAllText(Path.Combine(output, ".crybits-build"), "definitions/mygame.ore/stale.json\n");
            File.Copy(SecondAssembly, Path.Combine(modules, "Example.Module.dll"), overwrite: true);

            var outcome = service.Build(workspace.AuthoringRoot, workspace.AssetRoot, output, Revision, modules);

            Assert.True(outcome.Success);
            Assert.False(File.Exists(Path.Combine(output, "modules", "Stale.dll")));
            Assert.False(Directory.Exists(Path.Combine(output, "definitions")));
            Assert.Equal(
                File.ReadAllBytes(SecondAssembly),
                File.ReadAllBytes(Path.Combine(output, "modules", "Example.Module.dll"))
            );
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
                modules
            );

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
            var before = Directory
                .GetFiles(workspace.AuthoringRoot, "*", SearchOption.AllDirectories)
                .Order()
                .ToArray();
            var output = Path.Combine(workspace.AuthoringRoot, relative);

            var outcome = new ContentBuildService().Build(
                workspace.AuthoringRoot,
                workspace.AssetRoot,
                output,
                Revision,
                modules
            );

            Assert.False(outcome.Success);
            Assert.Contains(outcome.Diagnostics, diagnostic => diagnostic.Code == "cli.output.overlaps");
            Assert.Equal(
                before,
                Directory.GetFiles(workspace.AuthoringRoot, "*", SearchOption.AllDirectories).Order().ToArray()
            );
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
                missing
            );

            Assert.False(outcome.Success);
            Assert.Equal(1, outcome.ExitCode);
            Assert.Contains(outcome.Diagnostics, diagnostic =>
                diagnostic.Code == "cli.modules.missing"
                && diagnostic.Severity == Core.Diagnostics.DiagnosticSeverity.Error
            );
            Assert.False(Directory.Exists(Path.Combine(output, "modules")));
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("definitions")]
    public void Build_refuses_an_output_that_is_a_link_to_the_authoring_folder(string relative)
    {
        using var workspace = CompilerTestWorkspace.Create();
        using var scratch = new Scratch();
        var link = Path.Combine(scratch.Root, "game");
        Directory.CreateSymbolicLink(link, Path.Combine(workspace.AuthoringRoot, relative));
        var before = Sources(workspace.AuthoringRoot);

        var outcome = BuildWithModule(workspace, scratch, link);

        Assert.False(outcome.Success);
        Assert.Contains(outcome.Diagnostics, diagnostic => diagnostic.Code == "cli.output.overlaps");
        Assert.Equal(before, Sources(workspace.AuthoringRoot));
    }

    [Fact]
    public void Build_refuses_an_output_folder_when_the_authoring_folder_is_reached_through_a_link()
    {
        using var workspace = CompilerTestWorkspace.Create();
        using var scratch = new Scratch();
        var link = Path.Combine(scratch.Root, "project");
        Directory.CreateSymbolicLink(link, workspace.AuthoringRoot);

        var outcome = new ContentBuildService().Build(
            link,
            workspace.AssetRoot,
            workspace.AuthoringRoot,
            Revision,
            scratch.Modules
        );

        Assert.False(outcome.Success);
        Assert.Contains(outcome.Diagnostics, diagnostic => diagnostic.Code == "cli.output.overlaps");
    }

    [Fact]
    public void Build_does_not_write_through_a_linked_folder_inside_the_output()
    {
        using var workspace = CompilerTestWorkspace.Create();
        using var scratch = new Scratch();
        File.Copy(FirstAssembly, Path.Combine(scratch.Modules, "Linked.dll"));
        var elsewhere = Directory.CreateDirectory(Path.Combine(scratch.Root, "elsewhere")).FullName;
        Directory.CreateDirectory(scratch.Output);
        Directory.CreateSymbolicLink(Path.Combine(scratch.Output, "modules"), elsewhere);

        var outcome = BuildWithModule(workspace, scratch, scratch.Output);

        Assert.False(outcome.Success);
        Assert.Contains(outcome.Diagnostics, diagnostic => diagnostic.Code == "cli.modules.output_conflict");
        Assert.False(File.Exists(Path.Combine(scratch.Output, ".crybits-build")));
        Assert.Empty(Directory.GetFiles(elsewhere));
    }

    [Fact]
    public void Build_never_lists_a_target_that_is_the_same_file_as_its_source()
    {
        using var workspace = CompilerTestWorkspace.Create();
        using var scratch = new Scratch();
        var built = Path.Combine(
            Directory.CreateDirectory(Path.Combine(scratch.Output, "modules")).FullName,
            "Linked.dll"
        );
        File.Copy(FirstAssembly, built);
        var link = Path.Combine(scratch.Modules, "Linked.dll");
        File.CreateSymbolicLink(link, built);

        Assert.True(BuildWithModule(workspace, scratch, scratch.Output).Success);
        File.Delete(link);
        Assert.True(BuildWithModule(workspace, scratch, scratch.Output).Success);

        Assert.True(File.Exists(built));
    }

    [Theory]
    [InlineData("definitions/linked/victim.json")]
    [InlineData("definitions/..\\victim.json")]
    [InlineData("definitions/c:victim.json")]
    public void Build_does_not_delete_a_listed_file_it_cannot_trust(string entry)
    {
        using var workspace = CompilerTestWorkspace.Create();
        using var scratch = new Scratch();
        var outside = Directory.CreateDirectory(Path.Combine(scratch.Root, "outside")).FullName;
        Directory.CreateDirectory(Path.Combine(scratch.Output, "definitions"));
        Directory.CreateSymbolicLink(Path.Combine(scratch.Output, "definitions", "linked"), outside);

        // On Unix a backslash or a colon is part of a file name; on Windows it is a path.
        var victim = entry.Contains("linked", StringComparison.Ordinal)
            ? Path.Combine(outside, "victim.json")
            : Path.Combine(scratch.Output, entry);
        File.WriteAllText(victim, "keep");
        File.WriteAllLines(Path.Combine(scratch.Output, ".crybits-build"), [entry]);

        BuildWithModule(workspace, scratch, scratch.Output);

        Assert.Equal("keep", File.ReadAllText(victim));
    }

    [Theory]
    [InlineData("unicode", "")]
    [InlineData("unicode", "definitions")]
    [InlineData("unicode", "definitions/built")]
    [InlineData("unicode", "..")]
    [InlineData("firmlink", "")]
    [InlineData("firmlink", "definitions")]
    [InlineData("firmlink", "..")]
    public void Build_refuses_another_spelling_of_the_authoring_folder(string spelling, string relative)
    {
        using var workspace = CompilerTestWorkspace.Create();
        using var scratch = new Scratch();

        // Precomposed here; the alias below spells the accent as two characters.
        var project = Path.Combine(scratch.Root, "holder", "caf\u00e9");
        foreach (var file in Directory.GetFiles(workspace.AuthoringRoot, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(project, Path.GetRelativePath(workspace.AuthoringRoot, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }

        var alias =
            spelling == "unicode"
                ? project.Replace("caf\u00e9", "cafe\u0301", StringComparison.Ordinal)
                : "/System/Volumes/Data" + ContentPaths.ResolveRealPath(project);
        Assert.SkipUnless(Directory.Exists(alias), "This file system has no such second name for a folder.");
        var assets = workspace.AssetRoot.StartsWith(workspace.AuthoringRoot, StringComparison.Ordinal)
            ? project + workspace.AssetRoot[workspace.AuthoringRoot.Length..]
            : workspace.AssetRoot;
        var before = Sources(Path.Combine(scratch.Root, "holder"));

        for (var build = 0; build < 2; build++)
        {
            var outcome = new ContentBuildService().Build(
                project,
                assets,
                Path.Combine(alias, relative),
                Revision,
                scratch.Modules
            );

            Assert.False(outcome.Success);
            Assert.Contains(outcome.Diagnostics, diagnostic => diagnostic.Code == "cli.output.overlaps");
        }

        Assert.Equal(before, Sources(Path.Combine(scratch.Root, "holder")));
        Assert.False(Directory.Exists(Path.Combine(project, "definitions", "built")));
    }

    [Fact]
    public void Build_never_removes_a_file_that_was_in_the_output_before_it()
    {
        using var workspace = CompilerTestWorkspace.Create();
        using var scratch = new Scratch();
        var mine = Path.Combine(
            Directory.CreateDirectory(Path.Combine(scratch.Output, "modules")).FullName,
            "Example.Module.dll"
        );
        File.Copy(FirstAssembly, mine);

        Assert.True(BuildWithModule(workspace, scratch, scratch.Output).Success);
        File.Delete(Path.Combine(scratch.Modules, "Example.Module.dll"));
        Assert.True(BuildWithModule(workspace, scratch, scratch.Output).Success);

        Assert.True(File.Exists(mine));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Build_keeps_a_module_that_was_renamed_only_in_case(bool rebuilt)
    {
        using var workspace = CompilerTestWorkspace.Create();
        using var scratch = new Scratch();
        var source = Path.Combine(scratch.Modules, "Example.Module.dll");
        Assert.True(BuildWithModule(workspace, scratch, scratch.Output).Success);

        File.Delete(source);
        var renamed = rebuilt ? SecondAssembly : FirstAssembly;
        File.Copy(renamed, Path.Combine(scratch.Modules, "example.module.dll"));

        for (var build = 0; build < 2; build++)
        {
            var outcome = BuildWithModule(workspace, scratch, scratch.Output);

            Assert.True(outcome.Success, string.Join('\n', outcome.Diagnostics.Select(d => d.Message)));
            Assert.DoesNotContain(outcome.Diagnostics, diagnostic => diagnostic.Code == "cli.modules.kept");
            var copied = Assert.Single(Directory.GetFiles(Path.Combine(scratch.Output, "modules")));
            Assert.Equal(File.ReadAllBytes(renamed), File.ReadAllBytes(copied));
        }
    }

    private static ContentBuildOutcome BuildWithModule(
        CompilerTestWorkspace workspace,
        Scratch scratch,
        string output
    ) =>
        new ContentBuildService().Build(
            workspace.AuthoringRoot,
            workspace.AssetRoot,
            output,
            Revision,
            scratch.Modules
        );

    private static string[] Sources(string root) =>
        [.. Directory.GetFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];

    /// <summary>A temporary folder with a module folder holding one assembly and an empty output folder.</summary>
    private sealed class Scratch : IDisposable
    {
        public Scratch()
        {
            Root = Directory.CreateTempSubdirectory("crybits-cli-links-").FullName;
            Modules = Directory.CreateDirectory(Path.Combine(Root, "module-source")).FullName;
            Output = Directory.CreateDirectory(Path.Combine(Root, "output")).FullName;
            File.Copy(FirstAssembly, Path.Combine(Modules, "Example.Module.dll"));
        }

        public string Root { get; }

        public string Modules { get; }

        public string Output { get; }

        public void Dispose() => Directory.Delete(Root, recursive: true);
    }
}
