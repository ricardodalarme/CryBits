using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The Maps module: tiles and layers left, the canvas, the maps and the inspector right.</summary>
public sealed partial class MapModuleView : UserControl
{
    /// <summary>Creates the view.</summary>
    public MapModuleView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
