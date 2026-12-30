using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The options of the active tool and the selected cell.</summary>
public sealed partial class MapInspectorView : UserControl
{
    /// <summary>Creates the view.</summary>
    public MapInspectorView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
