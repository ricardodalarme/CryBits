using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Ui.Dialogs.Views;

/// <summary>The content of <see cref="NewProjectDialog"/>.</summary>
public sealed partial class NewProjectDialogView : UserControl
{
    /// <summary>Creates the view.</summary>
    public NewProjectDialogView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
