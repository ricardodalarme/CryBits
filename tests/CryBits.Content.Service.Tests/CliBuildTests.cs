using CryBits.Content.Cli.Commands;
using CryBits.Content.Cli.Services;
using CryBits.Content.Client;
using CryBits.Content.Service.Contracts;
using CryBits.Content.Service.Tests.Infrastructure;
using CryBits.Content.Workspace.Editing;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using Spectre.Console;

namespace CryBits.Content.Service.Tests;

/// <summary>Verifies the CLI's server-free validate and build paths and exit codes.</summary>
public sealed class CliBuildTests
{
    [Fact]
    public void Validate_and_build_are_deterministic_without_a_server()
    {
        var root = ContentFixture.CreateAuthoringRoot();
        try
        {
            var authoring = Path.Combine(root, "content");
            var assets = Path.Combine(root, "assets");
            var service = new ContentBuildService();

            var valid = service.Validate(authoring, assets, ContentFixture.SeedRevision);
            Assert.True(valid.Success);
            Assert.Equal(0, valid.ExitCode);
            Assert.Null(valid.BundlePath);

            var first = service.Build(authoring, assets, Path.Combine(root, "first.cbz"), ContentFixture.SeedRevision);
            Assert.True(first.Success);
            Assert.Equal(0, first.ExitCode);
            Assert.NotNull(first.BundlePath);

            var second = service.Build(authoring, assets, Path.Combine(root, "second.cbz"), ContentFixture.SeedRevision);
            Assert.True(second.Success);
            Assert.Equal(first.BundleHash, second.BundleHash);
            Assert.Equal(
                File.ReadAllBytes(first.BundlePath!),
                File.ReadAllBytes(second.BundlePath!));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Missing_authoring_root_fails_validation_and_build()
    {
        var service = new ContentBuildService();
        var missing = Path.Combine(Path.GetTempPath(), "crybits-missing-" + Path.GetRandomFileName());

        var validate = service.Validate(missing, missing, ContentRevision.Empty);
        Assert.False(validate.Success);
        Assert.Equal(1, validate.ExitCode);
        Assert.True(ContentBuildService.HasErrors(validate.Diagnostics));

        var build = service.Build(missing, missing, Path.Combine(missing, "out.cbz"), ContentRevision.Empty);
        Assert.False(build.Success);
        Assert.Equal(1, build.ExitCode);
    }

    [Fact]
    public async Task Publish_command_uploads_source_assets_and_publishes()
    {
        await using var host = await ContentServiceTestHost.CreateSqliteAsync();
        var root = ContentFixture.CreateRichAuthoringRoot();
        try
        {
            var writer = new StringWriter();
            var console = AnsiConsole.Create(
                new AnsiConsoleSettings
                {
                    Out = new AnsiConsoleOutput(writer),
                    ColorSystem = ColorSystemSupport.NoColors,
                });
            var command = new PublishCommand(new ContentBuildService(), new ContentClientFactory(), console);
            var settings = new PublishSettings
            {
                Path = Path.Combine(root, "content"),
                Assets = Path.Combine(root, "assets"),
                Server = host.Address,
                Token = ContentServiceTestHost.EditorToken,
                Json = true,
            };

            var code = await command.ExecuteAsync(
                null!,
                settings,
                TestContext.Current.CancellationToken);
            Assert.Equal(0, code);
            Assert.Contains("revision", writer.ToString(), StringComparison.Ordinal);

            using var client = host.CreateClient(ContentServiceTestHost.PublisherToken);
            var revisions = await client.ListRevisionsAsync(
                0,
                10,
                RevisionStatus.Validated,
                TestContext.Current.CancellationToken);
            Assert.Equal(1, revisions.Total);
            Assert.True(
                await client.HasAssetAsync(
                    ContentHash.From(ContentFixture.TextureBytes),
                    TestContext.Current.CancellationToken));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Json_output_is_stable()
    {
        var root = ContentFixture.CreateAuthoringRoot();
        try
        {
            var outcome = new ContentBuildService().Validate(
                Path.Combine(root, "content"),
                Path.Combine(root, "assets"),
                ContentFixture.SeedRevision);
            var first = CliOutput.Format(outcome, json: true);
            var second = CliOutput.Format(outcome, json: true);

            Assert.Equal(first, second);
            Assert.Contains("\"success\":true", first, StringComparison.Ordinal);
            Assert.Contains(ContentFixture.SeedRevision.Value.ToString("D"), first, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
