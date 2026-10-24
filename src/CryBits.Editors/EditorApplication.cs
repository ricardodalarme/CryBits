using Avalonia;
using Avalonia.Logging;

namespace CryBits.Editors;

/// <summary>
/// The bootstrap the editor host uses to build Avalonia.
/// </summary>
/// <remarks>
/// Tests build their own headless <see cref="AppBuilder"/> over the same <see cref="App"/> type, so the
/// XAML, theme, and view models under test are the ones the desktop host loads.
/// </remarks>
public static class EditorApplication
{
    /// <summary>Builds the desktop application builder.</summary>
    /// <returns>A builder configured with native platform detection and the Inter font.</returns>
    public static AppBuilder CreateAppBuilder() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace(LogEventLevel.Warning);

    /// <summary>Starts the desktop application with the classic lifetime.</summary>
    /// <param name="args">The process arguments.</param>
    /// <returns>The application exit code.</returns>
    public static int Run(string[] args) => CreateAppBuilder().StartWithClassicDesktopLifetime(args);
}
