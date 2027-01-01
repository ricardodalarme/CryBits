using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Localization;

/// <summary>The content of <see cref="AddLocalizationEntryDialog"/>.</summary>
public sealed partial class AddLocalizationEntryDialogView : UserControl
{
    /// <summary>Creates the view.</summary>
    public AddLocalizationEntryDialogView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
