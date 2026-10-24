using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Client.UI.Views;

/// <summary>The shop overlay view.</summary>
public sealed partial class ShopOverlayView : UserControl
{
    /// <summary>Creates the view.</summary>
    public ShopOverlayView() => AvaloniaXamlLoader.Load(this);
}

/// <summary>The party overlay view.</summary>
public sealed partial class PartyOverlayView : UserControl
{
    /// <summary>Creates the view.</summary>
    public PartyOverlayView() => AvaloniaXamlLoader.Load(this);
}

/// <summary>The trade overlay view.</summary>
public sealed partial class TradeOverlayView : UserControl
{
    /// <summary>Creates the view.</summary>
    public TradeOverlayView() => AvaloniaXamlLoader.Load(this);
}

/// <summary>The settings overlay view.</summary>
public sealed partial class SettingsOverlayView : UserControl
{
    /// <summary>Creates the view.</summary>
    public SettingsOverlayView() => AvaloniaXamlLoader.Load(this);
}
