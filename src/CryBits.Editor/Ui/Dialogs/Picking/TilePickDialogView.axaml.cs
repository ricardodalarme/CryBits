using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Ui.Dialogs.Picking;

/// <summary>The view of <see cref="TilePickDialog"/>.</summary>
public sealed partial class TilePickDialogView : UserControl
{
    /// <summary>Creates the view.</summary>
    public TilePickDialogView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
