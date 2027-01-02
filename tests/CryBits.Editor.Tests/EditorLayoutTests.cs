using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.PropertyGrid.Controls;
using Avalonia.VisualTree;
using CryBits.Content.Pipeline.Session;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Rendering;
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
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = EditorComposition.Build(EditorTestData.Options());
            var editor = provider.GetRequiredService<EditorViewModel>();
            var window = provider.GetRequiredService<ShellWindow>();
            window.Show();
            var shell = await editor.ShowAsync(
                EditorTestData.Folder(),
                new ProjectSession(EditorTestData.EmptyBase(), new FakeContentStore())
            );
            AvaloniaTestHost.Pump();

            var modules = Named<ListBox>(window, "Modules");
            Assert.Equal(shell.Modules.Count, modules.ItemCount);
            Assert.Same(shell.SelectedModule, modules.SelectedItem);

            AssertCommand(window, "New project", shell.Projects.NewProjectCommand);
            AssertCommand(window, "Open project", shell.Projects.OpenProjectCommand);
            AssertCommand(window, "Save", shell.Projects.SaveCommand);
            AssertCommand(window, "Undo", shell.UndoCommand);
            AssertCommand(window, "Redo", shell.RedoCommand);
            AssertCommand(window, "Revert", shell.RevertCommand);
            AssertCommand(window, "Validate", shell.Checking.ValidateCommand);
            AssertCommand(window, "Play", shell.Playing.PlayCommand);
            AssertCommand(window, "Stop", shell.Playing.StopPlayCommand);

            var host = window
                .GetVisualDescendants()
                .OfType<ContentControl>()
                .Single(static found => found.Name == "ModuleHost");
            Assert.True(
                host.Bounds.Width >= window.ClientSize.Width - 2,
                FormattableString.Invariant(
                    $"The module host is {host.Bounds.Width} wide in a {window.ClientSize.Width} window."
                )
            );

            var dock = window.GetVisualDescendants().OfType<ProblemsDock>().Single();
            var issues = Assert.IsType<Border>(dock.FindControl<Border>("IssuesPanel"));
            Assert.True(issues.IsVisible);
            Assert.True(shell.IsBottomPanelOpen);
            Assert.True(Assert.IsType<TextBox>(dock.FindControl<TextBox>("PlayOutput")).IsReadOnly);

            foreach (var module in shell.Modules)
            {
                shell.SelectedModule = module;
                AvaloniaTestHost.Pump();
                AvaloniaTestHost.Pump();
                var layout = window.GetVisualDescendants().OfType<Nox.Avalonia.ModuleLayout>().Single();
                Assert.Same(dock, layout.Bottom);
                // Only under the center: narrower than the module by the side panels.
                Assert.True(dock.Bounds.Width < layout.Bounds.Width - 100, module.Id);
                Assert.True(issues.Bounds.Height > 100, $"{module.Id}: {issues.Bounds.Height}");
            }

            var toggle = Named<ToggleButton>(window, "Validation and Play output");
            toggle.IsChecked = false;
            AvaloniaTestHost.Pump();
            Assert.False(shell.IsBottomPanelOpen);
            Assert.False(issues.IsVisible);
            var tabs = Named<ListBox>(window, "Bottom panel");
            Assert.True(
                dock.Bounds.Height >= tabs.Bounds.Height && dock.Bounds.Height < tabs.Bounds.Height + 8,
                $"closed {dock.Bounds.Height}, tabs {tabs.Bounds.Height}"
            );

            // Choosing a tab opens the panel again.
            shell.BottomTab = 1;
            AvaloniaTestHost.Pump();
            Assert.True(issues.IsVisible);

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
            using var module = new MapEditorViewModel(session);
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
            var layers = Named<ListBox>(view, "Tile layers");
            Assert.Equal(module.Layers.Rows.Count, layers.ItemCount);

            var paint = Named<ToggleButton>(view, "Tool Paint");
            Assert.True(paint.IsChecked);
            var select = Named<ToggleButton>(view, "Tool Select");
            Assert.False(select.IsChecked);
            Assert.NotNull(Named<Button>(view, "Fit map"));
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
            Assert.NotNull(filter);

            var tabs = Named<TabControl>(view, "Map properties and inspector");
            Assert.Equal(
                ["Inspector", "Map properties"],
                tabs.Items.OfType<TabItem>().Select(static tab => tab.Header?.ToString()).ToArray()
            );
            foreach (
                var (tool, control) in new[]
                {
                    (MapToolKind.Npc, "NPC"),
                    (MapToolKind.Warp, "Warp map"),
                    (MapToolKind.Attribute, "Attribute light"),
                }
            )
            {
                module.ActiveTool = tool;
                AvaloniaTestHost.Pump();
                Assert.True(Named<Control>(view, control).IsEffectivelyVisible);
            }

            module.ActiveTool = MapToolKind.Paint;
            tabs.SelectedIndex = 1;
            AvaloniaTestHost.Pump();
            var grid = Named<PropertyGrid>(view, "Map properties");
            Assert.Same(module.Properties.Adapter, grid.DataContext);

            module.Explorer.Filter = "missing";
            AvaloniaTestHost.Pump();
            Assert.Empty(module.Explorer.FilteredMaps);
            Assert.Equal(0, explorer.ItemCount);
            Assert.Single(module.Explorer.Choices);
            module.Explorer.Filter = string.Empty;
            AvaloniaTestHost.Pump();
            Assert.Single(module.Explorer.FilteredMaps);
            Assert.Equal(1, explorer.ItemCount);

            window.Close();
            AvaloniaTestHost.Pump();
        });

    [Fact]
    public Task ToolButtons_ChooseTheActiveToolAndKeepTheClickedToggleChecked() =>
        AvaloniaTestHost.Run(() =>
        {
            var baseSnapshot = MapTestData.PaintableBase();
            using var session = new ProjectSession(baseSnapshot, new FakeContentStore { BaseSnapshot = baseSnapshot });
            using var module = new MapEditorViewModel(session);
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

            Click(window, select);
            Assert.Equal(MapToolKind.Select, module.ActiveTool);
            Assert.True(select.IsChecked);
            Assert.False(paint.IsChecked);

            Click(window, select);
            AvaloniaTestHost.Pump();
            Assert.Equal(MapToolKind.Select, module.ActiveTool);
            Assert.True(select.IsChecked);

            Click(window, paint);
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
        using var module = new MapEditorViewModel(session);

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

    private static void Click(Window window, Control control)
    {
        var at = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, Avalonia.Input.MouseButton.Left);
        window.MouseUp(at, Avalonia.Input.MouseButton.Left);
        AvaloniaTestHost.Pump();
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
