using Avalonia;
using Avalonia.Headless;
using Avalonia.Skia;
using CryBits.Editor;

namespace CryBits.Editor.Tests;

/// <summary>
/// The Avalonia application builder the headless test session uses.
/// </summary>
/// <remarks>
/// It configures the same <see cref="App"/>, theme, and XAML as the desktop host, with headless input and
/// Skia off-screen drawing so rendered frames and screenshots work without a platform window or GPU surface.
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
