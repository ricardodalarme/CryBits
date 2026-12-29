using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Localization;

/// <summary>
/// The Localization module: locale tables, entry editing, preview, and validation.
/// </summary>
public sealed partial class LocalizationModuleView : UserControl
{
    /// <summary>Creates the view.</summary>
    public LocalizationModuleView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
