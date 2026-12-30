using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Ui.Dialogs.Views;

/// <summary>The content of <see cref="EntityPickerDialog"/>.</summary>
public sealed partial class EntityPickerDialogView : UserControl
{
    /// <summary>Creates the view.</summary>
    public EntityPickerDialogView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
