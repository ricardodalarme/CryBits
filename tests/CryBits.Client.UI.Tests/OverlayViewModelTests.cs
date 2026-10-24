using CryBits.Client.UI.Composition;
using CryBits.Client.UI.Theme;
using CryBits.Client.UI.ViewModels.Overlays;
using CryBits.UI.Theme;
using Xunit;

namespace CryBits.Client.UI.Tests;

/// <summary>
/// The overlay factory and settings bounds.
/// </summary>
public sealed class OverlayViewModelTests
{
    [Fact]
    public void Factory_UnknownKind_Throws()
    {
        var factory = new OverlayViewModelFactory(new AvaloniaShellAppearance(UiThemes.Dark));

        Assert.Throws<ArgumentOutOfRangeException>(() => factory.Create((OverlayKind)99));
    }

    [Fact]
    public void Factory_KnownKinds_ReturnTheirTypedOverlay()
    {
        var factory = new OverlayViewModelFactory(new AvaloniaShellAppearance(UiThemes.Dark));

        Assert.IsType<InventoryOverlayViewModel>(factory.Create(OverlayKind.Inventory));
        Assert.IsType<ShopOverlayViewModel>(factory.Create(OverlayKind.Shop));
        Assert.IsType<PartyOverlayViewModel>(factory.Create(OverlayKind.Party));
        Assert.IsType<TradeOverlayViewModel>(factory.Create(OverlayKind.Trade));
        Assert.IsType<SettingsOverlayViewModel>(factory.Create(OverlayKind.Settings));
    }

    [Fact]
    public void SettingsTextScale_ClampsToTheSupportedRange()
    {
        var settings = new SettingsOverlayViewModel(new AvaloniaShellAppearance(UiThemes.Dark))
        {
            TextScalePercent = 500,
        };
        Assert.Equal(200, settings.TextScalePercent);

        settings.TextScalePercent = 10;
        Assert.Equal(75, settings.TextScalePercent);
    }

    [Fact]
    public void SettingsVolumes_ClampToZeroHundred()
    {
        var settings = new SettingsOverlayViewModel(new AvaloniaShellAppearance(UiThemes.Dark))
        {
            MasterVolume = 500,
            MusicVolume = -20,
        };

        Assert.Equal(100, settings.MasterVolume);
        Assert.Equal(0, settings.MusicVolume);
    }
}
