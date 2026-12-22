using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editors.Views;

/// <summary>The Rules module: every number of <c>rules.json</c>.</summary>
public sealed partial class RulesModuleView : UserControl
{
    /// <summary>Creates the view.</summary>
    public RulesModuleView() => AvaloniaXamlLoader.Load(this);
}
