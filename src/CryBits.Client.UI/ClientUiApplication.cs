using Avalonia;
using Avalonia.Logging;

namespace CryBits.Client.UI;

/// <summary>
/// The bootstrap the client host uses to build Avalonia.
/// </summary>
/// <remarks>
/// <para>
/// The desktop host calls <see cref="CreateAppBuilder"/> and <see cref="Run(string[])"/> from a
/// <c>[STAThread]</c> entry point. Platform detection lives here rather than in <see cref="App"/> so the
/// application type stays a pure Avalonia application.
/// </para>
/// <para>
/// Tests build their own headless <see cref="AppBuilder"/> over the same <see cref="App"/> type, so the
/// XAML, theme, and view models under test are the ones the desktop host loads.
/// </para>
/// </remarks>
public static class ClientUiApplication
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
