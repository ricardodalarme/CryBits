using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.PropertyGrid.Controls;
using Avalonia.VisualTree;
using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Session;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>
/// The map Properties panel: generic immutable-record adaptation, workspace undo, saved files and
/// validation rows.
/// </summary>
public sealed class MapPropertiesGridTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public Task MapMaker_ChangesWeatherLightAndMusic_UndoesAndSeesItInTheSavedFile() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var dialogs = new FakeEditorDialogs();
            var services = new ServiceCollection();
            services.AddEditors(
                new EditorShellOptions
                {
                    ValidationDebounce = TimeSpan.Zero,
                    RecentProjectsFile = Path.Combine(_game, ".recent"),
                }
            );
            services.AddSingleton<IEditorDialogs>(dialogs);
            using var provider = services.BuildServiceProvider();
            var shell = provider.GetRequiredService<ShellViewModel>();
            var window = provider.GetRequiredService<ShellWindow>();
            window.Show();
            await shell.Projects.OpenProjectAsync(_game, ct);
            AvaloniaTestHost.Pump();
            Assert.Empty(dialogs.Errors);

            await shell.Assets.ImportAssetAsync(Path.Combine(_game, "audio", "click.wav"), AssetUse.Music);
            AvaloniaTestHost.Pump();
            Assert.True(
                dialogs.Errors.Count == 0,
                string.Join(" | ", dialogs.Errors.Select(static error => error.Title + ": " + error.Message))
            );

            var maps = (MapEditorViewModel)shell.Modules.Single(static module => module.Id == "maps");
            var villageId = EditorProjects
                .Open(_game)
                .Snapshot.Maps.Items.Single(static map => map.Definition.Name.Value == "map.village.name")
                .Definition.Id;
            maps.Draft.SelectMap(villageId);
            AvaloniaTestHost.Pump();

            var original = maps.Draft.Map!.Definition;
            var musicChoice = maps.Properties.MusicChoices.First(choice =>
                choice.Id is not null && choice.Id != original.Environment.Music
            );
            var musicId = musicChoice.Id!.Value;
            var music = new ReferenceChoice(musicId.Value.ToString("D"), musicChoice.Label);
            Assert.NotEqual(musicId, original.Environment.Music);

            Set(maps, "Environment.Indoors", true);
            Assert.True(maps.Draft.Map!.Definition.Environment.Indoors);
            Assert.False(original.Environment.Indoors);
            var afterWeather = maps.Draft.Map.Definition;

            Set(maps, "Environment.Darkness", 40);
            Assert.Equal(40, maps.Draft.Map!.Definition.Environment.Darkness);
            Assert.Equal(0, afterWeather.Environment.Darkness);
            Assert.True(maps.Draft.Map.Definition.Environment.Indoors);
            var afterLight = maps.Draft.Map.Definition;

            Set(maps, "Environment.Music", music);
            Assert.Equal(musicId, maps.Draft.Map!.Definition.Environment.Music);
            Assert.Equal(original.Environment.Music, afterLight.Environment.Music);
            Assert.Equal(40, maps.Draft.Map.Definition.Environment.Darkness);
            Assert.NotSame(original, maps.Draft.Map.Definition);

            shell.Undo();
            AvaloniaTestHost.Pump();
            Assert.Equal(original.Environment.Music, maps.Draft.Map!.Definition.Environment.Music);
            Assert.Equal(40, maps.Draft.Map.Definition.Environment.Darkness);
            Assert.True(maps.Draft.Map.Definition.Environment.Indoors);

            shell.Undo();
            AvaloniaTestHost.Pump();
            Assert.Equal(0, maps.Draft.Map!.Definition.Environment.Darkness);
            Assert.True(maps.Draft.Map.Definition.Environment.Indoors);

            shell.Undo();
            AvaloniaTestHost.Pump();
            Assert.False(maps.Draft.Map!.Definition.Environment.Indoors);
            Assert.False(shell.Checking.IsDirty);

            shell.Redo();
            shell.Redo();
            shell.Redo();
            AvaloniaTestHost.Pump();
            Assert.True(maps.Draft.Map!.Definition.Environment.Indoors);
            Assert.Equal(40, maps.Draft.Map.Definition.Environment.Darkness);
            Assert.Equal(musicId, maps.Draft.Map.Definition.Environment.Music);

            await shell.Projects.SaveAsync(ct);
            Assert.Equal("Saved.", shell.StatusMessage);
            var saved = EditorProjects.Open(_game).Snapshot.Maps.Items.Single(map => map.Definition.Id == villageId);
            Assert.True(saved.Definition.Environment.Indoors);
            Assert.Equal(40, saved.Definition.Environment.Darkness);
            Assert.Equal(musicId, saved.Definition.Environment.Music);

            var pictureChoice = maps.Properties.FogChoices.First(static choice => choice.Id is not null);
            var pictureId = pictureChoice.Id!.Value;
            Set(maps, "Minimap.Enabled", false);
            Set(maps, "Minimap.Picture", new ReferenceChoice(pictureId.Value.ToString("D"), pictureChoice.Label));
            Assert.False(maps.Draft.Map!.Definition.Minimap.Enabled);
            Assert.Equal(pictureId, maps.Draft.Map.Definition.Minimap.Picture);

            shell.Undo();
            shell.Undo();
            AvaloniaTestHost.Pump();
            Assert.True(maps.Draft.Map!.Definition.Minimap.Enabled);
            Assert.Null(maps.Draft.Map.Definition.Minimap.Picture);

            shell.Redo();
            shell.Redo();
            AvaloniaTestHost.Pump();
            await shell.Projects.SaveAsync(ct);
            var savedMinimap = EditorProjects
                .Open(_game)
                .Snapshot.Maps.Items.Single(map => map.Definition.Id == villageId)
                .Definition.Minimap;
            Assert.False(savedMinimap.Enabled);
            Assert.Equal(pictureId, savedMinimap.Picture);
            var text = File.ReadAllText(Path.Combine(_game, "maps", "village.json"));
            Assert.Contains("\"indoors\": true", text, StringComparison.Ordinal);
            Assert.Contains("\"darkness\": 40", text, StringComparison.Ordinal);
            Assert.Contains($"\"music\": \"{musicId.Value:D}\"", text, StringComparison.Ordinal);
            window.Close();
        });

    [Fact]
    public Task MapProperties_NameSizeAndFog_EditThroughTheAdapterAndUndo()
    {
        var baseSnapshot = MapTestData.PaintableBase();
        var gateway = new FakeContentStore { BaseSnapshot = baseSnapshot };
        using var session = new ProjectSession(baseSnapshot, gateway);
        using var module = new MapEditorViewModel();
        module.AttachSession(session);

        var original = module.Draft.Map!.Definition;
        Set(module, "Name", "Dusk Village");
        Assert.Equal("Dusk Village", TextOf(session, module.Draft.Map!.Definition.Name));
        Assert.Equal("Test Map", baseSnapshot.Localization.Get(original.Name));
        Assert.Equal(original.Name, module.Draft.Map.Definition.Name);

        session.Undo();
        Assert.Equal("Test Map", TextOf(session, module.Draft.Map!.Definition.Name));

        Set(module, "Width", 50);
        Assert.Equal(50, module.Draft.Map!.Definition.Bounds.Width);
        Assert.Equal(64, original.Bounds.Width);
        session.Undo();

        Set(module, "Height", 30);
        Assert.Equal(30, module.Draft.Map!.Definition.Bounds.Height);
        Assert.Equal(64, original.Bounds.Height);
        session.Undo();

        var fog = new ReferenceChoice(EditorTestData.TextureId.Value.ToString("D"), "tiles-nature.png");
        Set(module, "Environment.FogTexture", fog);
        Assert.Equal(EditorTestData.TextureId, module.Draft.Map!.Definition.Environment.FogTexture);
        Assert.Null(original.Environment.FogTexture);
        session.Undo();
        Assert.Null(module.Draft.Map!.Definition.Environment.FogTexture);

        var adapter = module.Properties.Adapter!;
        var width = adapter.GetProperties()["Width"]!;
        var exception = Assert.Throws<ArgumentException>(() => width.SetValue(adapter, 0));
        Assert.Contains("1 to 1024", exception.Message, StringComparison.Ordinal);
        Assert.Equal(64, module.Draft.Map!.Definition.Bounds.Width);

        var name = adapter.GetProperties()["Name"]!;
        Assert.Throws<ArgumentException>(() => name.SetValue(adapter, "  "));
        Assert.Equal("Test Map", TextOf(session, module.Draft.Map!.Definition.Name));
        return Task.CompletedTask;
    }

    [Fact]
    public Task PropertyGrid_EditsMapProperties_RefreshesAfterUndoAndShowsValidationErrors() =>
        AvaloniaTestHost.RunAsync(() =>
        {
            var musicId = new AssetId(Guid.Parse("66666666-0000-0000-0000-0000000000aa"));
            var assets = new AssetCatalog([
                .. MapTestData.Assets().Items,
                new AssetDescriptor(musicId, AssetKind.Music, ContentHash.FromUtf8("music"), 0, 0, 0, 0, 0),
            ]);
            var baseSnapshot = MapTestData.PaintableBase().WithAssets(assets);
            var gateway = new FakeContentStore { BaseSnapshot = baseSnapshot };
            using var session = new ProjectSession(baseSnapshot, gateway);
            using var module = new MapEditorViewModel();
            module.AttachSession(session);
            var view = new MapModuleView { DataContext = module };
            var window = new Window
            {
                Content = view,
                Width = 1440,
                Height = 900,
            };
            window.Show();
            AvaloniaTestHost.Pump();

            var grid = MapGrid(view);
            Assert.NotNull(grid);
            Assert.Equal("Map properties", AutomationProperties.GetName(grid!));
            foreach (
                var row in new[]
                {
                    "Name",
                    "Width",
                    "Height",
                    "Music",
                    "Darkness",
                    "Weather",
                    "Weather chance",
                    "Indoors",
                    "Fog image",
                    "Fog thickness",
                }
            )
            {
                Assert.NotNull(CellFor(grid!, row));
            }

            var name = Assert.IsType<TextBox>(CellFor(grid!, "Name"));
            name.Text = "Meadow";
            AvaloniaTestHost.Pump();
            Assert.Equal("Test Map", TextOf(session, module.Draft.Map!.Definition.Name));
            name.RaiseEvent(new FocusChangedEventArgs(InputElement.LostFocusEvent) { OldFocusedElement = name });
            AvaloniaTestHost.Pump();
            Assert.Equal("Meadow", TextOf(session, module.Draft.Map!.Definition.Name));
            session.Undo();
            AvaloniaTestHost.Pump();
            Assert.Equal("Test Map", TextOf(session, module.Draft.Map!.Definition.Name));
            Assert.Equal("Test Map", Assert.IsType<TextBox>(CellFor(grid!, "Name")).Text);

            var original = module.Draft.Map!.Definition;

            var indoors = Assert.IsAssignableFrom<CheckBox>(CellFor(grid!, "Indoors"));
            indoors.IsChecked = true;
            AvaloniaTestHost.Pump();
            Assert.True(module.Draft.Map!.Definition.Environment.Indoors);
            Assert.False(original.Environment.Indoors);

            var light = Assert.IsAssignableFrom<NumericUpDown>(CellFor(grid!, "Darkness"));
            light.Value = 40;
            light.RaiseEvent(new FocusChangedEventArgs(InputElement.LostFocusEvent) { OldFocusedElement = light });
            AvaloniaTestHost.Pump();
            Assert.Equal(40, module.Draft.Map!.Definition.Environment.Darkness);
            Assert.Equal(0, original.Environment.Darkness);

            var music = Assert.IsType<ReferencePickerControl>(CellFor(grid!, "Music"));
            var choose = music
                .GetVisualDescendants()
                .OfType<Button>()
                .Single(static button => AutomationProperties.GetName(button) == "Music: choose");
            choose.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            AvaloniaTestHost.Pump();
            var list = TopLevel
                .GetTopLevel(view)!
                .GetVisualDescendants()
                .OfType<ListBox>()
                .First(box =>
                    box.ItemsSource is IEnumerable<ReferenceChoice> choices
                    && choices.Any(choice => choice.Id == musicId.Value.ToString("D"))
                );
            var search = TopLevel
                .GetTopLevel(view)!
                .GetVisualDescendants()
                .OfType<TextBox>()
                .Single(box => AutomationProperties.GetName(box) == "Search Music");
            search.Text = "missing";
            AvaloniaTestHost.Pump();
            Assert.Equal(0, list.ItemCount);
            search.Text = string.Empty;
            AvaloniaTestHost.Pump();
            list.SelectedItem = list.ItemsSource!.Cast<ReferenceChoice>()
                .Single(choice => choice.Id == musicId.Value.ToString("D"));
            AvaloniaTestHost.Pump();
            Assert.Equal(musicId, module.Draft.Map!.Definition.Environment.Music);

            var clear = music
                .GetVisualDescendants()
                .OfType<Button>()
                .Single(static button => AutomationProperties.GetName(button) == "Clear Music");
            clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            AvaloniaTestHost.Pump();
            Assert.Null(module.Draft.Map!.Definition.Environment.Music);

            session.Undo();
            AvaloniaTestHost.Pump();
            Assert.Equal(musicId, module.Draft.Map!.Definition.Environment.Music);

            session.Undo();
            AvaloniaTestHost.Pump();
            Assert.Null(module.Draft.Map!.Definition.Environment.Music);

            session.Undo();
            AvaloniaTestHost.Pump();
            Assert.Equal(0, module.Draft.Map!.Definition.Environment.Darkness);
            Assert.True(module.Draft.Map.Definition.Environment.Indoors);

            session.Undo();
            AvaloniaTestHost.Pump();
            Assert.False(module.Draft.Map!.Definition.Environment.Indoors);
            Assert.False(Assert.IsAssignableFrom<CheckBox>(CellFor(grid!, "Indoors")).IsChecked);
            Assert.Equal(0, Assert.IsAssignableFrom<NumericUpDown>(CellFor(grid!, "Darkness")).Value);

            var width = Assert.IsAssignableFrom<NumericUpDown>(CellFor(grid!, "Width"));
            width.Value = 0;
            width.RaiseEvent(new FocusChangedEventArgs(InputElement.LostFocusEvent) { OldFocusedElement = width });
            AvaloniaTestHost.Pump();
            Assert.Equal(64, module.Draft.Map!.Definition.Bounds.Width);
            Assert.NotEmpty(DataValidationErrors.GetErrors(width) ?? []);

            window.Close();
            AvaloniaTestHost.Pump();
            return Task.CompletedTask;
        });

    private static void Set(MapEditorViewModel module, string property, object? value)
    {
        var adapter = module.Properties.Adapter!;
        var descriptor = adapter.GetProperties()[property]!;
        descriptor.SetValue(adapter, value);
    }

    private static string TextOf(ProjectSession session, Content.Localization.LocalizationKey key)
    {
        Assert.True(session.TryGetDraftSnapshot(out var snapshot));
        return snapshot.Localization.Get(key);
    }

    private static string DisplayText(TextBlock block) =>
        !string.IsNullOrEmpty(block.Text)
            ? block.Text
            : string.Concat(block.Inlines?.OfType<Run>().Select(static run => run.Text) ?? []);

    private static Control? CellFor(Visual root, string displayName)
    {
        foreach (
            var label in root.GetVisualDescendants()
                .OfType<TextBlock>()
                .Where(block => !block.Classes.Contains("Header") && DisplayText(block) == displayName)
        )
        {
            if (label.Parent is not Grid grid)
            {
                continue;
            }

            var row = Grid.GetRow(label);
            var cell = grid
                .Children.OfType<Control>()
                .FirstOrDefault(child =>
                    !ReferenceEquals(child, label) && Grid.GetRow(child) == row && Grid.GetColumn(child) == 1
                );
            if (cell is not null)
            {
                return cell;
            }
        }

        return null;
    }

    // The grid lives on the second tab of the right panel.
    private static PropertyGrid MapGrid(MapModuleView view)
    {
        view.GetVisualDescendants()
            .OfType<TabControl>()
            .Single(static tabs => AutomationProperties.GetName(tabs) == "Map properties and inspector")
            .SelectedIndex = 1;
        AvaloniaTestHost.Pump();
        return view.GetVisualDescendants().OfType<PropertyGrid>().Single();
    }
}
