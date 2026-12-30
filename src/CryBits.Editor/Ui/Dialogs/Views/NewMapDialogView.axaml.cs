using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Ui.Dialogs.Views;

/// <summary>The content of <see cref="NewMapDialog"/>.</summary>
public sealed partial class NewMapDialogView : UserControl
{
    /// <summary>Creates the view.</summary>
    public NewMapDialogView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
