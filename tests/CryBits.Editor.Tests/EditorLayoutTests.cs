using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.PropertyGrid.Controls;
using Avalonia.VisualTree;
using CryBits.Content.Pipeline.Session;
using CryBits.Editor.Composition;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Rendering;
using CryBits.Editor.ViewModels;
using CryBits.Editor.Views;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>
/// The map-first editor layout: a top toolbar, a dominant Skia canvas, tileset and layers left,
/// Map Explorer and properties right, and a collapsible problems panel.
/// </summary>
public sealed class EditorLayoutTests
{
    [Fact]
    public Task Shell_HasTopToolbarModuleNavigationAndCollapsibleProblemsPanel() =>
        AvaloniaTestHost.Run(() =>
        {
            using var provider = EditorComposition.Build(EditorTestData.Options());
            var shell = provider.GetRequiredService<ShellViewModel>();
            var window = provider.GetRequiredService<ShellWindow>();
            window.Show();
            AvaloniaTestHost.Pump();

            var modules = Named<ListBox>(window, "Modules");
            Assert.Equal(shell.Modules.Count, modules.ItemCount);
            Assert.Same(shell.SelectedModule, modules.SelectedItem);

            AssertCommand(window, "New project", shell.NewProjectCommand);
            AssertCommand(window, "Open project", shell.OpenProjectCommand);
            AssertCommand(window, "Save", shell.SaveCommand);
            AssertCommand(window, "Undo", shell.UndoCommand);
            AssertCommand(window, "Redo", shell.RedoCommand);
            AssertCommand(window, "Revert", shell.RevertCommand);
            AssertCommand(window, "Validate", shell.ValidateCommand);
            AssertCommand(window, "Play", shell.PlayCommand);
            AssertCommand(window, "Stop", shell.StopPlayCommand);

            var host = Assert.IsType<ContentControl>(window.FindControl<ContentControl>("ModuleHost"));
            Assert.True(
                host.Bounds.Width >= window.ClientSize.Width - 2,
                FormattableString.Invariant(
                    $"The module host is {host.Bounds.Width} wide in a {window.ClientSize.Width} window."
                )
            );

            var issues = Assert.IsType<Border>(window.FindControl<Border>("IssuesPanel"));
            Assert.False(issues.IsVisible);
            Assert.False(shell.IsBottomPanelOpen);
            var output = Assert.IsType<TextBox>(window.FindControl<TextBox>("PlayOutput"));
            Assert.True(output.IsReadOnly);

            var toggle = Named<ToggleButton>(window, "Validation and Play output");
            toggle.IsChecked = true;
            AvaloniaTestHost.Pump();
            Assert.True(shell.IsBottomPanelOpen);
            Assert.True(issues.IsVisible);

            toggle.IsChecked = false;
            AvaloniaTestHost.Pump();
            Assert.False(shell.IsBottomPanelOpen);
            Assert.False(issues.IsVisible);

            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), block =>
                block.IsEffectivelyVisible && string.Equals(block.Text, shell.StatusMessage, StringComparison.Ordinal)
            );

            window.Close();
            AvaloniaTestHost.Pump();
        });

    [Theory]
    [InlineData(1440, 900)]
    [InlineData(1920, 1080)]
    public Task MapView_ShowsTilesetAndLayersLeftCanvasCenterAndExplorerPropertiesRight(int width, int height) =>
        AvaloniaTestHost.Run(() =>
        {
            var baseSnapshot = MapTestData.PaintableBase();
            using var session = new ProjectSession(baseSnapshot, new FakeContentStore { BaseSnapshot = baseSnapshot });
            using var module = new MapEditorViewModel();
            module.AttachSession(session);
            var view = new MapModuleView { DataContext = module };
            var window = new Window
            {
                Content = view,
                Width = width,
                Height = height,
            };
            window.Show();
            AvaloniaTestHost.Pump();

            var palette = Named<ComboBox>(view, "Tileset palette");
            Assert.Equal(module.Brush.Entries.Count, palette.ItemCount);
            var picker = Assert.Single(view.GetVisualDescendants().OfType<TilePickerControl>());
            var layers = Named<ListBox>(view, "Layers");
            Assert.Equal(module.LayerNames.Count, layers.ItemCount);

            var mapSelector = Named<ComboBox>(view, "Map");
            Assert.Equal(module.Explorer.Choices.Count, mapSelector.ItemCount);
            var paint = Named<ToggleButton>(view, "Tool Paint");
            Assert.True(paint.IsChecked);
            var select = Named<ToggleButton>(view, "Tool Select");
            Assert.False(select.IsChecked);
            Assert.NotNull(Named<Button>(view, "Fit map"));
            Assert.NotNull(Named<ComboBox>(view, "Layer"));
            Assert.NotNull(Named<ComboBox>(view, "Paint flags"));

            var canvas = Assert.Single(view.GetVisualDescendants().OfType<MapCanvasControl>());
            Assert.True(
                canvas.Bounds.Width > view.Bounds.Width * 0.45,
                $"Canvas width {canvas.Bounds.Width} of {view.Bounds.Width}."
            );
            Assert.True(
                canvas.Bounds.Height > view.Bounds.Height * 0.7,
                $"Canvas height {canvas.Bounds.Height} of {view.Bounds.Height}."
            );

            var paletteX = palette.TranslatePoint(default, view)!.Value.X;
            var pickerX = picker.TranslatePoint(default, view)!.Value.X;
            var canvasX = canvas.TranslatePoint(default, view)!.Value.X;
            Assert.True(paletteX < canvasX, "The tileset palette should be left of the canvas.");
            Assert.True(pickerX < canvasX, "The tile picker should be left of the canvas.");

            var filter = Named<TextBox>(view, "Filter maps");
            var explorer = Named<ListBox>(view, "Map Explorer");
            var explorerX = explorer.TranslatePoint(default, view)!.Value.X;
            Assert.True(explorerX >= canvasX + canvas.Bounds.Width - 2, "Map Explorer should be right of the canvas.");
            Assert.NotNull(Named<Button>(view, "New map"));
            Assert.NotNull(Named<Button>(view, "Delete map"));
            Assert.NotNull(Named<TextBox>(view, "New map name"));
            Assert.NotNull(filter);

            var grid = Named<PropertyGrid>(view, "Map properties");
            Assert.Same(module.Properties.Adapter, grid.DataContext);
            var tabs = Named<TabControl>(view, "Map properties and inspector");
            Assert.Equal(
                ["Properties", "Inspector"],
                tabs.Items.OfType<TabItem>().Select(static tab => tab.Header?.ToString()).ToArray()
            );
            tabs.SelectedIndex = 1;
            AvaloniaTestHost.Pump();
            Assert.True(Named<ComboBox>(view, "NPC").IsEffectivelyVisible);
            Assert.True(Named<ComboBox>(view, "Warp map").IsEffectivelyVisible);
            Assert.True(Named<TextBox>(view, "Attribute light").IsEffectivelyVisible);

            module.Explorer.Filter = "missing";
            AvaloniaTestHost.Pump();
            Assert.Empty(module.Explorer.FilteredMaps);
            Assert.Equal(0, explorer.ItemCount);
            Assert.Single(module.Explorer.Choices);
            module.Explorer.Filter = string.Empty;
            AvaloniaTestHost.Pump();
            Assert.Single(module.Explorer.FilteredMaps);
            Assert.Equal(1, explorer.ItemCount);

            tabs.SelectedIndex = 0;
            AvaloniaTestHost.Pump();
            if (Environment.GetEnvironmentVariable("CRYBITS_SCREENSHOTS") is { } folder)
            {
                var frame = window.CaptureRenderedFrame();
                frame?.Save(
                    Path.Combine(folder, FormattableString.Invariant($"layout-map-{width}x{height}.png")),
                    new Avalonia.Media.Imaging.PngBitmapEncoderOptions()
                );
            }

            window.Close();
            AvaloniaTestHost.Pump();
        });

    [Fact]
    public Task MapPicker_StillShowsTheMapAfterPickingOrRenamingOne() =>
        AvaloniaTestHost.Run(() =>
        {
            var baseSnapshot = MapTestData.TwoMapBase();
            using var session = new ProjectSession(baseSnapshot, new FakeContentStore { BaseSnapshot = baseSnapshot });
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
            var picker = Named<ComboBox>(view, "Map");

            module.Explorer.SelectedEntry = module.Explorer.FilteredMaps[1];
            AvaloniaTestHost.Pump();
            Assert.Equal(1, picker.SelectedIndex);

            picker.SelectedIndex = 0;
            AvaloniaTestHost.Pump();
            Assert.Equal(0, picker.SelectedIndex);
            Assert.Equal(module.Explorer.FilteredMaps[0], module.Explorer.SelectedEntry);

            window.Close();
            AvaloniaTestHost.Pump();
        });

    [Fact]
    public Task ToolButtons_ChooseTheActiveToolAndKeepTheClickedToggleChecked() =>
        AvaloniaTestHost.Run(() =>
        {
            var baseSnapshot = MapTestData.PaintableBase();
            using var session = new ProjectSession(baseSnapshot, new FakeContentStore { BaseSnapshot = baseSnapshot });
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

            var select = Named<ToggleButton>(view, "Tool Select");
            var paint = Named<ToggleButton>(view, "Tool Paint");

            select.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            AvaloniaTestHost.Pump();
            Assert.Equal(MapToolKind.Select, module.ActiveTool);
            Assert.True(select.IsChecked);
            Assert.False(paint.IsChecked);

            select.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            AvaloniaTestHost.Pump();
            Assert.Equal(MapToolKind.Select, module.ActiveTool);
            Assert.True(select.IsChecked);

            paint.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            AvaloniaTestHost.Pump();
            Assert.Equal(MapToolKind.Paint, module.ActiveTool);
            Assert.True(paint.IsChecked);
            Assert.False(select.IsChecked);

            window.Close();
            AvaloniaTestHost.Pump();
        });

    [Fact]
    public void MapExplorer_FiltersSelectsAndCreatesAndDeletesMaps()
    {
        var baseSnapshot = MapTestData.TwoMapBase();
        using var session = new ProjectSession(baseSnapshot, new FakeContentStore { BaseSnapshot = baseSnapshot });
        using var module = new MapEditorViewModel();
        module.AttachSession(session);

        Assert.Equal(2, module.Explorer.FilteredMaps.Count);
        Assert.Equal(module.Explorer.FilteredMaps.Count, module.Explorer.Choices.Count);

        module.Explorer.Filter = "test";
        Assert.Equal(2, module.Explorer.FilteredMaps.Count);
        module.Explorer.Filter = "missing";
        Assert.Empty(module.Explorer.FilteredMaps);
        Assert.Null(module.Explorer.SelectedEntry);
        Assert.Equal(2, module.Explorer.Choices.Count);
        module.Explorer.Filter = string.Empty;
        Assert.Equal(2, module.Explorer.FilteredMaps.Count);
        Assert.NotNull(module.Explorer.SelectedEntry);

        var second = module.Explorer.FilteredMaps[1];
        module.Explorer.SelectedEntry = second;
        Assert.Equal(second.Id, module.Draft.Map!.Definition.Id);
        Assert.Same(module.Explorer.FilteredMaps[1], module.Explorer.SelectedEntry);

        module.Explorer.DeleteMapCommand.Execute(null);
        Assert.Single(module.Explorer.FilteredMaps);
        Assert.Single(module.Explorer.Choices);

        module.Explorer.NewMapName = "Bonus glade";
        module.Explorer.NewMapWidth = 12;
        module.Explorer.NewMapHeight = 9;
        Assert.True(module.Explorer.NewMapCommand.CanExecute(null));
        module.Explorer.NewMapCommand.Execute(null);
        Assert.Equal(2, module.Explorer.FilteredMaps.Count);
        Assert.Contains(module.Explorer.FilteredMaps, static entry => entry.Name == "Bonus glade");
    }

    private static void AssertCommand(Visual root, string automationName, System.Windows.Input.ICommand expected)
    {
        var button = Named<Button>(root, automationName);
        Assert.Same(expected, button.Command);
    }

    private static T Named<T>(Visual root, string automationName)
        where T : Control =>
        root.GetVisualDescendants()
            .OfType<T>()
            .Single(control =>
                string.Equals(AutomationProperties.GetName(control), automationName, StringComparison.Ordinal)
            );
}
