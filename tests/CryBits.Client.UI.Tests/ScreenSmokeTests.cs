using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Logging;
using Avalonia.Threading;
using CryBits.Client.UI.Design;
using CryBits.Client.UI.Views;
using CryBits.Client.UI.ViewModels.Overlays;
using Xunit;

namespace CryBits.Client.UI.Tests;

/// <summary>
/// Every screen loads, binds, lays out, and runs a render pass under the headless platform.
/// </summary>
public sealed class ScreenSmokeTests
{
    [Fact]
    public Task LoginScreen_LoadsAndRenders() => AvaloniaTestHost.Run(() =>
        ShowAndAssert(new LoginView { DataContext = DesignData.Login }));

    [Fact]
    public Task CharacterSelectScreen_LoadsAndRenders() => AvaloniaTestHost.Run(() =>
        ShowAndAssert(new CharacterSelectView { DataContext = DesignData.CharacterSelect }));

    [Fact]
    public Task GameScreen_LoadsAndRenders() => AvaloniaTestHost.Run(() =>
        ShowAndAssert(new GameView { DataContext = DesignData.Game }));

    [Fact]
    public Task InventoryOverlay_LoadsAndRenders() => AvaloniaTestHost.Run(() =>
        ShowAndAssert(new InventoryOverlayView { DataContext = DesignData.Inventory }));

    [Fact]
    public Task ShopOverlay_LoadsAndRenders() => AvaloniaTestHost.Run(() =>
        ShowAndAssert(new ShopOverlayView { DataContext = DesignData.Shop }));

    [Fact]
    public Task PartyOverlay_LoadsAndRenders() => AvaloniaTestHost.Run(() =>
        ShowAndAssert(new PartyOverlayView { DataContext = DesignData.Party }));

    [Fact]
    public Task TradeOverlay_LoadsAndRenders() => AvaloniaTestHost.Run(() =>
        ShowAndAssert(new TradeOverlayView { DataContext = DesignData.Trade }));

    [Fact]
    public Task SettingsOverlay_LoadsAndRenders() => AvaloniaTestHost.Run(() =>
        ShowAndAssert(new SettingsOverlayView { DataContext = DesignData.Settings }));

    [Fact]
    public Task ApplicationDataTemplates_ResolveEveryScreenAndOverlay() => AvaloniaTestHost.Run(() =>
    {
        AssertTemplate<LoginView>(DesignData.Login);
        AssertTemplate<CharacterSelectView>(DesignData.CharacterSelect);
        AssertTemplate<GameView>(DesignData.Game);
        AssertTemplate<InventoryOverlayView>(DesignData.Inventory);
        AssertTemplate<ShopOverlayView>(DesignData.Shop);
        AssertTemplate<PartyOverlayView>(DesignData.Party);
        AssertTemplate<TradeOverlayView>(DesignData.Trade);
        AssertTemplate<SettingsOverlayView>(DesignData.Settings);
    });

    [Fact]
    public Task DesignTimeData_IsAvailableForEveryScreen() => AvaloniaTestHost.Run(() =>
    {
        Assert.NotNull(DesignData.Login);
        Assert.NotNull(DesignData.CharacterSelect);
        Assert.NotNull(DesignData.Game);
        Assert.NotNull(DesignData.Inventory);
        Assert.NotNull(DesignData.Shop);
        Assert.NotNull(DesignData.Party);
        Assert.NotNull(DesignData.Trade);
        Assert.NotNull(DesignData.Settings);

        Assert.NotEmpty(DesignData.CharacterSelect.Characters);
        Assert.NotEmpty(DesignData.Inventory.Slots);
        Assert.NotEmpty(DesignData.Shop.Offers);
        Assert.NotEmpty(DesignData.Party.Members);
        Assert.False(string.IsNullOrEmpty(DesignData.Game.ViewState.PlayerName));
    });

    private static void ShowAndAssert(Control content)
    {
        var window = new Window { Width = 1280, Height = 720, Content = content };
        window.Show();
        AvaloniaTestHost.Pump();

        Assert.True(content.IsEffectivelyVisible);
        Assert.True(content.Bounds.Width > 0);
        Assert.True(content.Bounds.Height > 0);

        // Headless drawing does not return a bitmap, but the call drives the render pass; a control that
        // throws while drawing fails the test.
        _ = window.CaptureRenderedFrame();

        window.Close();
        AvaloniaTestHost.Pump();
    }

    private static void AssertTemplate<TView>(object viewModel)
        where TView : Control
    {
        var host = new ContentControl { Content = viewModel };
        var window = new Window { Width = 1024, Height = 768, Content = host };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.IsType<TView>(host.Presenter?.Child);

        window.Close();
        Dispatcher.UIThread.RunJobs();
    }
}
