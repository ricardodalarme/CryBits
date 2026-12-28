using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.PropertyGrid.Controls;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Views;

/// <summary>
/// The Maps module view: tilesets, Skia canvas, properties grid, and tile inspector.
/// </summary>
public sealed partial class MapModuleView : UserControl
{
    /// <summary>Creates the view.</summary>
    public MapModuleView()
    {
        AvaloniaXamlLoader.Load(this);
        if (this.FindControl<PropertyGrid>("MapPropertyGrid") is { } grid)
        {
            PropertyGridEditors.Install(grid);
        }
    }

    private void OnTilePicked(object? sender, EventArgs e)
    {
        if (DataContext is MapEditorViewModel map)
        {
            map.ActiveTool = MapToolKind.Paint;
        }
    }

    private void OnToolClick(object? sender, RoutedEventArgs e)
    {
        if (
            DataContext is not MapEditorViewModel map
            || sender is not ToggleButton { Tag: string name } toggle
            || !Enum.TryParse(name, ignoreCase: false, out MapToolKind tool)
        )
        {
            return;
        }

        if (map.ActiveTool != tool)
        {
            map.ActiveTool = tool;
            return;
        }

        // Clicking the active tool must not leave its toggle button unchecked.
        toggle.IsChecked = true;
    }
}
