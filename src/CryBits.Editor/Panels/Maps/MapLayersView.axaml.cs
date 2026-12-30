using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The tile layers, which one is painted on and which are shown.</summary>
public sealed partial class MapLayersView : UserControl
{
    /// <summary>Creates the view.</summary>
    public MapLayersView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
