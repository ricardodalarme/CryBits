using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using CryBits.Content.Pipeline.Folders;
using CryBits.Editor.Panels.Assets;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>The Images and sounds screen over the sample game.</summary>
public sealed class AssetScreenTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public Task Files_are_filtered_described_and_linked_to_what_uses_them() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var services = new ServiceCollection();
            services.AddEditors(
                new EditorShellOptions
                {
                    ValidationDebounce = TimeSpan.Zero,
                    RecentProjectsFile = Path.Combine(_game, ".recent"),
                }
            );
            services.AddSingleton<IEditorDialogs>(new FakeEditorDialogs());
            using var provider = services.BuildServiceProvider();
            var shell = provider.GetRequiredService<ShellViewModel>();
            var window = provider.GetRequiredService<ShellWindow>();
            window.Width = 1440;
            window.Height = 900;
            window.Show();
            await shell.Projects.OpenProjectAsync(_game, TestContext.Current.CancellationToken);
            var assets = shell.AssetsModule;
            shell.SelectedModule = assets;
            AvaloniaTestHost.Pump();

            var icons = assets.Browser.Folders.Single(static folder => folder.Name == "Icons");
            assets.Browser.SelectedFolder = icons;
            Assert.Equal(icons.Count, assets.Browser.Images.Count);
            Assert.False(assets.Browser.HasSounds);
            assets.Browser.SelectedFolder = assets.Browser.Folders[0];

            var used = assets.Browser.Images.First(row =>
            {
                assets.Selected = row;
                return row.Path.StartsWith("icons/", StringComparison.Ordinal) && assets.Details.Used.Count > 0;
            });
            AvaloniaTestHost.Pump();
            AvaloniaTestHost.Screenshot(window, "assets");
            Assert.NotNull(assets.Details.Preview);
            Assert.Equal(used.Name, assets.Details.Name);
            var lists = window.GetVisualDescendants().OfType<ListBox>().Select(AutomationProperties.GetName).ToArray();
            Assert.Contains("Files", lists);
            Assert.Contains("Sound files", lists);

            assets.Browser.Layout = "List";
            AvaloniaTestHost.Pump();
            AvaloniaTestHost.Screenshot(window, "assets-list");

            assets.Details.Used.Rows[0].Open.Execute(null);
            Assert.NotSame(assets, shell.SelectedModule);
            window.Close();
        });

    [Fact]
    public void Sounds_and_images_are_imported_each_with_their_own_use()
    {
        var dialog = new ImportAssetsDialog("Icons", ["sounds/hit.wav", "textures/coin.png"])
        {
            Title = "Import assets",
        };
        Assert.False(dialog.CanAccept);

        dialog.Add(["/a/coin.png", "/a/hit.wav", "/a/notes.psd"]);

        Assert.Equal(
            [new AssetImport("/a/coin.png", AssetUse.Icon), new AssetImport("/a/hit.wav", AssetUse.Sound)],
            dialog.Accepted
        );
        Assert.Equal(
            ["New", "New copy, the name is taken", "Not supported"],
            dialog.Files.Select(static file => file.Result)
        );
    }
}
