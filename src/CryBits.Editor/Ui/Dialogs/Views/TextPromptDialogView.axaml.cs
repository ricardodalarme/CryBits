using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Ui.Dialogs.Views;

/// <summary>The content of <see cref="TextPromptDialog"/>.</summary>
public sealed partial class TextPromptDialogView : UserControl
{
    /// <summary>Creates the view.</summary>
    public TextPromptDialogView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
