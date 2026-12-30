using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Maps;

/// <summary>Where the warp tool leads.</summary>
public sealed partial class MapWarpToolView : UserControl
{
    /// <summary>Creates the view.</summary>
    public MapWarpToolView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
