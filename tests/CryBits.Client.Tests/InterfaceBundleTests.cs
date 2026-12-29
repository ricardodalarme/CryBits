using CryBits.Client.Content;
using CryBits.Client.Interface;
using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline;
using CryBits.Core.Ids;

namespace CryBits.Client.Tests;

/// <summary>The client reads its Gum interface from the compiled bundle, not from loose files.</summary>
public sealed class InterfaceBundleTests
{
    [Fact]
    public void The_compiled_bundle_carries_the_interface_and_the_client_reads_it_in_memory()
    {
        var sample = SampleRoot();
        var output = Directory.CreateTempSubdirectory("crybits-ui-bundle-").FullName;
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
                    Effects: CryBits.Gameplay.Shared.Registration.RpgShared.Model.Effects
                )
            );
            Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));

            // A stale loose interface beside the bundle must not change what the client loads.
            var looseFolder = Path.Combine(output, "ui", "Screens");
            Directory.CreateDirectory(looseFolder);
            File.WriteAllText(
                Path.Combine(looseFolder, "Login.gusj"), /*lang=json,strict*/
                "{\"Name\":\"Stale\"}"
            );

            var cache = new ContentCache();
            var game = GameFolder.Open(output, cache);
            Assert.NotEmpty(game.UiFiles);
            Assert.Contains(game.UiFiles, static file => file.Path == "Game.gumj");
            Assert.Contains(game.UiFiles, static file => file.Path == "Screens/Login.gusj");
            Assert.Contains(game.UiFiles, static file => file.Path == "UISpriteSheet.png");
            Assert.Contains(game.UiFiles, static file => file.Path.StartsWith("FontCache/", StringComparison.Ordinal));
            Assert.Contains(game.UiFiles, static file => file.Path == "Fonts/LiberationSans-Regular.ttf");

            var files = InterfaceFiles.FromBundle(game.UiFiles, game.Snapshot.Revision);
            Assert.True(files.IsBundled);
            Assert.EndsWith("Game.gumj", files.ProjectPath, StringComparison.Ordinal);
            Assert.True(files.TryRead("Screens/Login.gusj", out var login));
            var original = File.ReadAllText(Path.Combine(sample, "ui", "Screens", "Login.gusj"));
            Assert.Equal(original, System.Text.Encoding.UTF8.GetString(login));
            Assert.False(files.TryRead("Screens/DoesNotExist.gusj", out _));
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    [Fact]
    public async Task A_bundle_rebuilt_on_disk_is_read_again_when_the_server_names_it()
    {
        var sample = SampleRoot();
        var output = Directory.CreateTempSubdirectory("crybits-reload-").FullName;
        try
        {
            Compile(ContentRevision.New());
            var game = GameFolder.Open(output, new ContentCache());
            var rebuilt = ContentRevision.New();
            Compile(rebuilt);

            var loaded = await game.LoadAsync(rebuilt, TestContext.Current.CancellationToken);

            Assert.True(loaded.Success, loaded.Error);
            Assert.Equal(rebuilt, game.Snapshot.Revision);
            var unknown = await game.LoadAsync(ContentRevision.New(), TestContext.Current.CancellationToken);
            Assert.False(unknown.Success);
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }

        void Compile(ContentRevision revision)
        {
            var result = ContentCompiler.Compile(
                new ContentCompileRequest(
                    sample,
                    Path.Combine(sample, "assets"),
                    revision,
                    ContentSchemaVersion.Current,
                    Strict: true,
                    Path.Combine(output, "content.cbz"),
                    Effects: CryBits.Gameplay.Shared.Registration.RpgShared.Model.Effects
                )
            );
            Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));
        }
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
