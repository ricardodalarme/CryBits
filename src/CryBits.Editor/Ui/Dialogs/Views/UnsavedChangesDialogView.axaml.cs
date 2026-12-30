using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Ui.Dialogs.Views;

/// <summary>The content of <see cref="UnsavedChangesDialog"/>.</summary>
public sealed partial class UnsavedChangesDialogView : UserControl
{
    /// <summary>Creates the view.</summary>
    public UnsavedChangesDialogView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
