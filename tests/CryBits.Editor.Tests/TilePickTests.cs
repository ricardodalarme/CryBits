using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>Cells chosen by clicking a map, from a definition form and from the map's rules.</summary>
public sealed class TilePickTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();
    private readonly FakeEditorDialogs _dialogs = new();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public Task A_class_start_picked_on_another_map_is_one_undo_step() =>
        RunAsync(
            async (shell, window) =>
            {
                var definitions = (DefinitionEditorViewModel)
                    shell.Modules.Single(static module => module.Id == "definitions");
                shell.SelectedModule = definitions;
                definitions.SelectedKind = ContentType.Of<ClassDefinition>();
                AvaloniaTestHost.Pump();
                var ct = TestContext.Current.CancellationToken;
                var before = EditorProjects.Open(_game).Snapshot;
                var start = before.Definitions.Classes.All[0];
                var target = before.Maps.Items.First(map => map.Definition.Id != start.StartMap).Definition;
                var tile = new TilePosition(target.Bounds.X + 2, target.Bounds.Y + 3);
                _dialogs.Click = (target.Id, tile);

                DefinitionScreen.Press(window, "Pick Spawn on map");
                await shell.Projects.SaveAsync(ct);

                var picked = EditorProjects.Open(_game).Snapshot.Definitions.Classes.All[0];
                Assert.Equal(target.Id, picked.StartMap);
                Assert.Equal(tile, picked.StartPosition);
                shell.Undo();
                await shell.Projects.SaveAsync(ct);
                var undone = EditorProjects.Open(_game).Snapshot.Definitions.Classes.All[0];
                Assert.Equal(start.StartMap, undone.StartMap);
                Assert.Equal(start.StartPosition, undone.StartPosition);
            }
        );

    [Fact]
    public Task A_return_point_is_picked_from_the_map_rules() =>
        RunAsync(
            async (shell, window) =>
            {
                var before = EditorProjects.Open(_game).Snapshot.Maps.Items;
                var cave = before.Single(static map => map.Definition.Name.Value == "map.cave.name").Definition;
                var village = before.Single(static map => map.Definition.Name.Value == "map.village.name").Definition;
                var maps = (MapEditorViewModel)shell.Modules.Single(static module => module.Id == "maps");
                maps.Draft.SelectMap(cave.Id);
                var tile = new TilePosition(village.Bounds.X + 4, village.Bounds.Y + 1);
                _dialogs.Click = (village.Id, tile);

                Assert.Equal(cave.Id, maps.Draft.Map?.Definition.Id);
                await maps.PickReturnPointCommand.ExecuteAsync();

                var respawn = maps.Draft.Map!.Definition.Death.Respawn;
                Assert.Equal(village.Id, respawn?.Map);
                Assert.Equal(tile, respawn?.Position);
                shell.Undo();
                Assert.NotEqual(village.Id, maps.Draft.Map!.Definition.Death.Respawn?.Map);
            }
        );

    private Task RunAsync(Func<ShellViewModel, ShellWindow, Task> test) =>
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
            services.AddSingleton<IEditorDialogs>(_dialogs);
            using var provider = services.BuildServiceProvider();
            var editor = provider.GetRequiredService<EditorViewModel>();
            var window = provider.GetRequiredService<ShellWindow>();
            window.Show();
            await editor.OpenProjectAsync(_game, TestContext.Current.CancellationToken);
            var shell = editor.Workspace!;
            AvaloniaTestHost.Pump();
            await test(shell, window);
        });
}
