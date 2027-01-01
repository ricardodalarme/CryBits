using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Tilesets;

/// <summary>The content of <see cref="NewTilesetDialog"/>.</summary>
public sealed partial class NewTilesetDialogView : UserControl
{
    /// <summary>Creates the view.</summary>
    public NewTilesetDialogView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
