using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Ui.Dialogs.Views;

/// <summary>The content of <see cref="MessageDialog"/>.</summary>
public sealed partial class MessageDialogView : UserControl
{
    /// <summary>Creates the view.</summary>
    public MessageDialogView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
