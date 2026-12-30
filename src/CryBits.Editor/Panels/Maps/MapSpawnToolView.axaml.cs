using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The kind and facing of the spawn a click places.</summary>
public sealed partial class MapSpawnToolView : UserControl
{
    /// <summary>Creates the view.</summary>
    public MapSpawnToolView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
