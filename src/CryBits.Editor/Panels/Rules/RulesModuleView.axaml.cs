using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Rules;

/// <summary>The Rules module: the settings of <c>rules.json</c> and the damage formula.</summary>
public sealed partial class RulesModuleView : UserControl
{
    /// <summary>Creates the view.</summary>
    public RulesModuleView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
