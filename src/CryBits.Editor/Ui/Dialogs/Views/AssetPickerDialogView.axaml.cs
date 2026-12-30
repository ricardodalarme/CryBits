using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Ui.Dialogs.Views;

/// <summary>The content of <see cref="AssetPickerDialog"/>.</summary>
public sealed partial class AssetPickerDialogView : UserControl
{
    /// <summary>Creates the view.</summary>
    public AssetPickerDialogView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
