using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>The map editor's fields for dying on a map, on the sample's cave, which names a return place.</summary>
public sealed class MapDeathRuleViewTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public Task Looking_at_maps_leaves_their_return_place_and_the_project_clean() =>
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
            var editor = provider.GetRequiredService<EditorViewModel>();
            var window = provider.GetRequiredService<ShellWindow>();
            window.Show();
            await editor.OpenProjectAsync(_game, TestContext.Current.CancellationToken);
            var shell = editor.Workspace!;
            AvaloniaTestHost.Pump();
            var maps = (MapEditorViewModel)shell.Modules.Single(static module => module.Id == "maps");
            var all = EditorProjects.Open(_game).Snapshot.Maps.Items;
            var cave = all.Single(static map => map.Definition.Name.Value == "map.cave.name").Definition;
            var village = all.Single(static map => map.Definition.Name.Value == "map.village.name").Definition;

            shell.SelectedModule = maps;
            AvaloniaTestHost.Pump();
            var tabs = window
                .GetVisualDescendants()
                .OfType<TabControl>()
                .First(static control =>
                    control.Items.OfType<TabItem>().Any(static item => item.Header is "Map properties")
                );
            tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(static item => item.Header is "Map properties");
            AvaloniaTestHost.Pump();

            foreach (var id in new[] { cave.Id, village.Id, cave.Id })
            {
                maps.Draft.SelectMap(id);
                AvaloniaTestHost.Pump();
            }

            var picker = window
                .GetVisualDescendants()
                .OfType<ComboBox>()
                .Single(static box => AutomationProperties.GetName(box) == "Return map");
            Assert.Equal(cave.Death, maps.Draft.Map!.Definition.Death);
            Assert.False(shell.Checking.IsDirty);
            Assert.Equal(maps.Rules.ReturnMapIndex, picker.SelectedIndex);
            Assert.NotEqual(0, picker.SelectedIndex);
            window.Close();
        });
}
