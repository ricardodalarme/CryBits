using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Validation;

/// <summary>The severity and module filters.</summary>
public sealed partial class ValidationFilterView : UserControl
{
    /// <summary>Creates the view.</summary>
    public ValidationFilterView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
