using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Rules;

/// <summary>The numbers the formula is tried with.</summary>
public sealed partial class FormulaTesterView : UserControl
{
    /// <summary>Creates the view.</summary>
    public FormulaTesterView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
