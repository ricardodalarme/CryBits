using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Client.UI.Views;

/// <summary>
/// The inventory overlay view.
/// </summary>
public sealed partial class InventoryOverlayView : UserControl
{
    /// <summary>Creates the view.</summary>
    public InventoryOverlayView() => AvaloniaXamlLoader.Load(this);
}
