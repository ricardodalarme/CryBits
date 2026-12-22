using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using CryBits.Editors.Modules.Maps;

namespace CryBits.Editors.Views;

/// <summary>
/// The Maps module view: tilesets, Skia canvas, and tile inspector.
/// </summary>
public sealed partial class MapModuleView : UserControl
{
    /// <summary>Creates the view.</summary>
    public MapModuleView() => AvaloniaXamlLoader.Load(this);

    private void OnTilePicked(object? sender, EventArgs e)
    {
        if (DataContext is MapEditorViewModel map)
        {
            map.ActiveTool = MapToolKind.Paint;
        }
    }
}
