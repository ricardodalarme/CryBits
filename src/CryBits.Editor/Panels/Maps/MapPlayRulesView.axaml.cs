using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Maps;

/// <summary>Fighting, copies and dying on the open map.</summary>
public sealed partial class MapPlayRulesView : UserControl
{
    /// <summary>Creates the view.</summary>
    public MapPlayRulesView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
