using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Ui.Dialogs.Views;

/// <summary>The content of <see cref="ChangeListDialog"/>.</summary>
public sealed partial class ChangeListDialogView : UserControl
{
    /// <summary>Creates the view.</summary>
    public ChangeListDialogView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
