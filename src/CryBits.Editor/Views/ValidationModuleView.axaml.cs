using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editors.Views;

/// <summary>
/// The Validation module view.
/// </summary>
public sealed partial class ValidationModuleView : UserControl
{
    /// <summary>Creates the view.</summary>
    public ValidationModuleView() => AvaloniaXamlLoader.Load(this);
}
