using Avalonia;
using Avalonia.Headless;

namespace CryBits.Editor.Panels.Agent;

/// <summary>Builds the headless Avalonia application the agent editor process uses.</summary>
public static class EditorHeadlessEntryPoint
{
    /// <summary>Builds the headless application with off-screen Skia drawing for pictures.</summary>
    /// <returns>The Avalonia application builder.</returns>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder
            .Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .UseSkia()
            .WithInterFont();
}
