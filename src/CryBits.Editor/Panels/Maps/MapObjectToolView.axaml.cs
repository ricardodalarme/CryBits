using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The ready-made object the object tool places.</summary>
public sealed partial class MapObjectToolView : UserControl
{
    /// <summary>Creates the view.</summary>
    public MapObjectToolView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
