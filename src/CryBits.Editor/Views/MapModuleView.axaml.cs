using Avalonia.Controls;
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
}
