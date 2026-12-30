using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Localization;

/// <summary>The locales and their checks.</summary>
public sealed partial class LocaleListView : UserControl
{
    /// <summary>Creates the view.</summary>
    public LocaleListView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
