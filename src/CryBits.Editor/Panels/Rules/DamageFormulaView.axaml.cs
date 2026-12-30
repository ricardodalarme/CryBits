using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Rules;

/// <summary>The damage formula box.</summary>
public sealed partial class DamageFormulaView : UserControl
{
    /// <summary>Creates the view.</summary>
    public DamageFormulaView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
