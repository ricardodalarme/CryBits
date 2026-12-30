using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The attribute the attribute tool writes.</summary>
public sealed partial class MapAttributeToolView : UserControl
{
    /// <summary>Creates the view.</summary>
    public MapAttributeToolView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
