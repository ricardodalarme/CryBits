using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using CryBits.Client.UI.Design;
using CryBits.Client.UI.Theme;
using CryBits.Client.UI.ViewModels;
using CryBits.Client.UI.ViewModels.Overlays;
using CryBits.Client.UI.Views.Controls;
using CryBits.UI.Hud;
using CryBits.UI.Theme;
using Xunit;

namespace CryBits.Client.UI.Tests;

/// <summary>
/// The Avalonia HUD control and the theme/text-scale projection.
/// </summary>
public sealed class HudControlTests
{
    [Fact]
    public Task HudControl_CreatesOneControlPerDrawableElement() => AvaloniaTestHost.Run(() =>
    {
        var binder = new HudBinder(new HudRuntime(HudDocuments.Classic), UiThemes.Dark);
        var state = new HudViewState
        {
            PlayerName = "Aria",
            Level = 4,
            Vitals = new HudVitals(50, 25, 100, 50),
            Chat = [new HudChatLine(0, HudChatChannel.System, string.Empty, "Hello.")],
        };

        var hud = new HudControl { Binder = binder, ViewState = state };
        var window = new Window { Width = 1280, Height = 720, Content = hud };
        window.Show();
        AvaloniaTestHost.Pump();

        Assert.False(hud.Frame.Elements.IsDefaultOrEmpty);
        int drawable = hud.Frame.Elements.Count(e => e.Kind != HudElementKind.Container);
        Assert.Equal(drawable, hud.Elements.Count);

        Assert.True(hud.TryGetElementControl(HudElementIds.PlayerName, out Control? name));
        Assert.IsType<TextBlock>(name);
        Assert.Equal("Aria", ((TextBlock)name!).Text);
        Assert.True(name!.IsVisible);

        Assert.True(hud.TryGetElementControl(HudElementIds.HealthBar, out Control? health));
        var bar = Assert.IsType<Grid>(health);
        Assert.True(bar.Bounds.Width > 0);

        // The value text sits on a theme-surface chip so it is readable over the fill and the empty track.
        var value = Assert.IsType<TextBlock>(bar.Children[2]);
        Assert.IsType<SolidColorBrush>(value.Background);

        Assert.True(hud.TryGetElementControl(HudElementIds.InventoryButton, out Control? button));
        Assert.IsType<Button>(button);
        Assert.Equal("hud.button.inventory", ((Button)button!).Content);

        window.Close();
        AvaloniaTestHost.Pump();
    });

    [Fact]
    public Task HudControl_UpdatesInPlaceWhenTheStateChanges() => AvaloniaTestHost.Run(() =>
    {
        var binder = new HudBinder(new HudRuntime(HudDocuments.Classic), UiThemes.Dark);
        var hud = new HudControl
        {
            Binder = binder,
            ViewState = new HudViewState { PlayerName = "Aria", Vitals = new HudVitals(100, 0, 100, 0) },
        };
        var window = new Window { Width = 1280, Height = 720, Content = hud };
        window.Show();
        AvaloniaTestHost.Pump();

        Assert.True(hud.TryGetElementControl(HudElementIds.PlayerName, out Control? before));
        int children = hud.Children.Count;

        hud.ViewState = new HudViewState { PlayerName = "Bram", Vitals = new HudVitals(20, 0, 100, 0), IsAlive = false };
        AvaloniaTestHost.Pump();

        Assert.True(hud.TryGetElementControl(HudElementIds.PlayerName, out Control? after));
        Assert.Same(before, after);
        Assert.Equal("Bram", ((TextBlock)after!).Text);
        Assert.Equal(children, hud.Children.Count);

        Assert.True(hud.TryGetElementControl(HudElementIds.DeathNotice, out Control? death));
        Assert.True(death!.IsVisible);

        window.Close();
        AvaloniaTestHost.Pump();
    });

    [Fact]
    public Task HudControl_ReplaysBindingsFromTheSameTypedDocument() => AvaloniaTestHost.Run(() =>
    {
        var binder = new HudBinder(new HudRuntime(HudDocuments.Classic), UiThemes.Dark);
        var hud = new HudControl { Binder = binder, ViewState = HudViewState.Empty };
        var window = new Window { Width = 1920, Height = 1080, Content = hud };
        window.Show();
        AvaloniaTestHost.Pump();

        Assert.Equal(1920, hud.Frame.Viewport.Width);
        Assert.Equal(1080, hud.Frame.Viewport.Height);

        HudBounds button = hud.Frame.Get(HudElementIds.InventoryButton).Bounds;
        Assert.True(button.X > 0);
        Assert.InRange(button.Right, 0, 1920);

        window.Close();
        AvaloniaTestHost.Pump();
    });

    [Fact]
    public Task ShellAppearance_UpdatesTheScaledTextResources() => AvaloniaTestHost.Run(() =>
    {
        Application application = Application.Current!;
        var appearance = new AvaloniaShellAppearance(UiThemes.Dark);

        appearance.SetTextScale(1.5);

        Assert.Equal(1.5, appearance.TextScale);
        double body = (double)application.Resources[UiThemeResourceKeys.Font(UiThemeTokenNames.StyleBody)]!;
        Assert.Equal(Math.Round(14 * 1.5), body);

        Assert.Throws<ArgumentOutOfRangeException>(() => appearance.SetTextScale(3.0));

        appearance.SetTextScale(1.0);
        Assert.Equal(14, (double)application.Resources[UiThemeResourceKeys.Font(UiThemeTokenNames.StyleBody)]!);
    });

    [Fact]
    public Task SettingsOverlay_AppliesAndResetsTheTextScale() => AvaloniaTestHost.Run(() =>
    {
        var appearance = new AvaloniaShellAppearance(UiThemes.Dark);
        var settings = new SettingsOverlayViewModel(appearance)
        {
            TextScalePercent = 150,
        };

        settings.ApplyCommand.Execute(null);
        Assert.Equal(1.5, appearance.TextScale);
        Assert.Equal(UiStrings.SettingsApplied, settings.Notice);

        settings.ResetCommand.Execute(null);
        Assert.Equal(1.0, appearance.TextScale);
    });

    [Fact]
    public Task ThemeResources_DefineEveryBrushAndFontToken() => AvaloniaTestHost.Run(() =>
    {
        UiTheme theme = UiThemes.Dark;
        Application application = Application.Current!;

        foreach (UiColorToken color in theme.Colors)
        {
            Assert.True(application.TryGetResource(
                UiThemeResourceKeys.Brush(color.Token),
                null,
                out object? brush));
            Assert.IsType<SolidColorBrush>(brush);
        }

        foreach (UiTextStyle style in theme.TextStyles)
        {
            Assert.True(application.TryGetResource(
                UiThemeResourceKeys.Font(style.Token),
                null,
                out object? size));
            Assert.IsType<double>(size);
        }
    });
}
