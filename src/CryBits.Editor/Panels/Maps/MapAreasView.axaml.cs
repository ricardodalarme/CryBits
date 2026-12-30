using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The rectangular areas of the open map.</summary>
public sealed partial class MapAreasView : UserControl
{
    /// <summary>Creates the view.</summary>
    public MapAreasView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
