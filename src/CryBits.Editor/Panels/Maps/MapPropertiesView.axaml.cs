using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.PropertyGrid.Controls;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The properties, rules and areas of the open map.</summary>
public sealed partial class MapPropertiesView : UserControl
{
    /// <summary>Creates the view.</summary>
    public MapPropertiesView()
    {
        AvaloniaXamlLoader.Load(this);
        if (this.FindControl<PropertyGrid>("MapPropertyGrid") is { } grid)
        {
            PropertyGridEditors.Install(grid);
        }
    }
}
