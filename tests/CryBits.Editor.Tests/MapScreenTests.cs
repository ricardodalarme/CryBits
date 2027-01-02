using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Panels.Tilesets;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>The Maps and Tilesets screens over the sample game.</summary>
public sealed class MapScreenTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => TestFolders.Delete(_game);

    [Fact]
    public Task Screens_show_layers_cell_details_and_the_tile_atlas() =>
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
            window.Width = 1440;
            window.Height = 900;
            window.Show();
            await editor.OpenProjectAsync(_game, TestContext.Current.CancellationToken);
            var shell = editor.Workspace!;
            var maps = (MapEditorViewModel)shell.Modules.Single(static module => module.Id == "maps");
            shell.SelectedModule = maps;
            maps.Draft.SelectMap(
                EditorProjects
                    .Open(_game)
                    .Snapshot.Maps.Items.Single(static map => map.Definition.Name.Value == "map.village.name")
                    .Definition.Id
            );
            var picker = window
                .GetVisualDescendants()
                .OfType<ComboBox>()
                .Single(static box => AutomationProperties.GetName(box) == "Tileset palette");
            AvaloniaTestHost.Pump();
            Assert.Equal(maps.Brush.SelectedIndex, picker.SelectedIndex);
            maps.Brush.SelectedIndex = 1;
            foreach (var entry in maps.Explorer.FilteredMaps.Reverse().ToArray())
            {
                maps.Draft.SelectMap(entry.Id);
                AvaloniaTestHost.Pump();
                Assert.True(picker.SelectedIndex >= 0);
                Assert.Equal(maps.Brush.SelectedIndex, picker.SelectedIndex);
            }

            var water = maps.Brush.Entries.First(static entry => entry.Autotile is not null);
            maps.Brush.SelectedIndex = maps.Brush.Entries.ToList().IndexOf(water);
            maps.ActiveTool = MapToolKind.Paint;
            Assert.True(maps.Tiles.Paint(new(3, 3), continueStroke: false), maps.Status);
            maps.Brush.SelectedIndex = 0;
            maps.PickTile(new(3, 3));
            Assert.Equal(water.Autotile!.Name, maps.Brush.Entry!.Autotile?.Name);

            var open = maps.Draft.Map!.Definition.Id;
            maps.ShowErrors([DocumentPath.Map(open)]);
            Assert.True(maps.Explorer.SelectedEntry!.HasError);
            maps.ShowErrors([]);
            Assert.False(maps.Explorer.SelectedEntry!.HasError);

            // A problem only the workspace validation knows marks the map too.
            var peopled = EditorProjects
                .Open(_game)
                .Snapshot.Maps.Items.First(static map => map.Definition.Npcs.Length > 0);
            maps.Draft.SelectMap(peopled.Definition.Id);
            var npc = peopled.Definition.Npcs[0];
            maps.Tiles.SetCollision(npc.Position, blocked: true);
            await shell.Checking.ValidateAsync(TestContext.Current.CancellationToken);
            AvaloniaTestHost.Pump();
            Assert.True(maps.Explorer.SelectedEntry!.HasError);
            maps.Draft.SelectMap(
                EditorProjects
                    .Open(_game)
                    .Snapshot.Maps.Items.Single(static map => map.Definition.Name.Value == "map.village.name")
                    .Definition.Id
            );
            maps.Canvas.ShowGrid = true;
            maps.Inspector.SelectTile(new(6, 6));
            AvaloniaTestHost.Pump();
            AvaloniaTestHost.Screenshot(window, "maps");
            // The layer that is painted on stays marked after switching between maps.
            var layerList = window
                .GetVisualDescendants()
                .OfType<ListBox>()
                .Single(static box => AutomationProperties.GetName(box) == "Tile layers");
            foreach (var entry in maps.Explorer.FilteredMaps.Concat(maps.Explorer.FilteredMaps).ToArray())
            {
                maps.Draft.SelectMap(entry.Id);
                AvaloniaTestHost.Pump();
                Assert.NotNull(layerList.SelectedItem);
                Assert.Same(maps.Layers.Selected, layerList.SelectedItem);
            }

            maps.Draft.SelectMap(
                EditorProjects
                    .Open(_game)
                    .Snapshot.Maps.Items.Single(static map => map.Definition.Name.Value == "map.village.name")
                    .Definition.Id
            );
            maps.Inspector.SelectTile(new(6, 6));
            AvaloniaTestHost.Pump();
            Assert.Contains(maps.Inspector.Rows, static row => row.Label == "Ground" && row.Value != "None");

            var painted = maps.Inspector.Selection!.ActiveTile!.Value;
            maps.ActiveTool = MapToolKind.Select;
            maps.PickTile(new(6, 6));
            Assert.Equal(MapToolKind.Paint, maps.ActiveTool);
            Assert.Equal((painted.SourceX, painted.SourceY), (maps.Brush.SourceX, maps.Brush.SourceY));

            maps.ActiveTool = MapToolKind.Object;
            window
                .GetVisualDescendants()
                .OfType<TabControl>()
                .Single(static tabs => AutomationProperties.GetName(tabs) == "Map properties and inspector")
                .SelectedIndex = 1;
            AvaloniaTestHost.Pump();
            AvaloniaTestHost.Screenshot(window, "maps-properties");

            maps.Canvas.ShowGrid = false;
            var shown = maps.Canvas.BuildFrame(640, 480)!.CommandCount;
            maps.Layers.Rows.OfType<MapLayerRow>().Single(static row => row.Name == "Ground").IsShown = false;
            Assert.True(maps.Canvas.BuildFrame(640, 480)!.CommandCount < shown);

            var tilesets = (TilesetEditorViewModel)shell.Modules.Single(static module => module.Id == "tilesets");
            shell.SelectedModule = tilesets;
            AvaloniaTestHost.Pump();
            tilesets.Atlas.Selected = tilesets.Atlas.Tiles[1];
            AvaloniaTestHost.Pump();
            AvaloniaTestHost.Screenshot(window, "tilesets");
            Assert.NotNull(tilesets.List.Selected!.Thumbnail);
            Assert.NotEmpty(tilesets.Usage.Used.Rows);
            window.Close();
        });
}
