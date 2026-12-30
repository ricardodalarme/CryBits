using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Ui.Dialogs.Views;

/// <summary>The content of <see cref="OpenProjectDialog"/>.</summary>
public sealed partial class OpenProjectDialogView : UserControl
{
    /// <summary>Creates the view.</summary>
    public OpenProjectDialogView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
