using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Validation;

/// <summary>The Validation module: filters, problems and the selected one.</summary>
public sealed partial class ValidationModuleView : UserControl
{
    /// <summary>Creates the view.</summary>
    public ValidationModuleView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
