using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Maps;

/// <summary>What the paint tool puts down.</summary>
public sealed partial class MapBrushView : UserControl
{
    /// <summary>Creates the view.</summary>
    public MapBrushView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
