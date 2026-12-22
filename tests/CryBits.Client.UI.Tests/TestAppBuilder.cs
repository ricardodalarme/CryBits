using Avalonia;
using Avalonia.Headless;
using Avalonia.Skia;
using CryBits.Client.UI;

namespace CryBits.Client.UI.Tests;

/// <summary>
/// The Avalonia application builder the headless test session uses.
/// </summary>
/// <remarks>
/// It configures the same <see cref="App"/>, theme, and XAML as the desktop host, with Skia rendering into the
/// headless framebuffer so screenshots are real and still need no platform window.
/// </remarks>
public static class TestAppBuilder
{
    /// <summary>Builds the headless application.</summary>
    /// <returns>The application builder.</returns>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .UseSkia()
            .WithInterFont();
}
