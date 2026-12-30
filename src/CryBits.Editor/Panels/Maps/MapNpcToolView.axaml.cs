using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The NPC the NPC tool places.</summary>
public sealed partial class MapNpcToolView : UserControl
{
    /// <summary>Creates the view.</summary>
    public MapNpcToolView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
