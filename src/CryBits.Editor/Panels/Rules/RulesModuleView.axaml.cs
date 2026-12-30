using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Rules;

/// <summary>The Rules module: one group of <c>rules.json</c> at a time, with the tools that belong to it.</summary>
public sealed partial class RulesModuleView : UserControl
{
    /// <summary>Creates the view.</summary>
    public RulesModuleView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
