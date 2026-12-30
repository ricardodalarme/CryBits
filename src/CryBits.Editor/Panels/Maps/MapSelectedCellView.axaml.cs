using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The selected cell and what can be done with what stands on it.</summary>
public sealed partial class MapSelectedCellView : UserControl
{
    /// <summary>Creates the view.</summary>
    public MapSelectedCellView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
