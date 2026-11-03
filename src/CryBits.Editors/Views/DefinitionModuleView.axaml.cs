using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editors.Views;

/// <summary>
/// The Definitions module: typed definition lists, forms, and reference pickers.
/// </summary>
public sealed partial class DefinitionModuleView : UserControl
{
    /// <summary>Creates the view.</summary>
    public DefinitionModuleView() => AvaloniaXamlLoader.Load(this);
}
