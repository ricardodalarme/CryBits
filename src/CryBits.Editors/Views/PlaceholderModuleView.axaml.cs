using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editors.Views;

/// <summary>
/// The placeholder view for modules implemented in a later package.
/// </summary>
public sealed partial class PlaceholderModuleView : UserControl
{
    /// <summary>Creates the view.</summary>
    public PlaceholderModuleView() => AvaloniaXamlLoader.Load(this);
}
