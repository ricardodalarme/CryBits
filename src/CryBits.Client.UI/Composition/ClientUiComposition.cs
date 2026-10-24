using CryBits.Client.Runtime.Input;
using CryBits.Client.UI.Adapters;
using CryBits.Client.UI.Ports;
using CryBits.Client.UI.Theme;
using CryBits.Client.UI.ViewModels;
using CryBits.Client.UI.ViewModels.Overlays;
using CryBits.Client.UI.Views;
using CryBits.Client.UI.Views.Controls;
using CryBits.UI.Hud;
using CryBits.UI.Theme;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Client.UI.Composition;

/// <summary>
/// The composition root for the Avalonia shell.
/// </summary>
/// <remarks>
/// <para>
/// Registration is explicit and constructor based. There is no service locator: a view model receives
/// its ports through its constructor, and the only objects the application resolves are the shell window
/// and the shell view model the lifetime owns.
/// </para>
/// <para>
/// The session ports are registered with placeholders so the shell starts and shows precise errors without
/// a client host. W8-H's composition replaces <see cref="IClientSessionCommands"/>,
/// <see cref="IClientUiEventSource"/>, and <see cref="IItemLabelResolver"/> with the live implementations
/// before the window is shown; no screen checks which one it received.
/// </para>
/// </remarks>
public static class ClientUiComposition
{
    /// <summary>Registers the shell, the screens, and their view models.</summary>
    /// <param name="services">The service collection to fill.</param>
    /// <param name="options">The UI options, or <see langword="null"/> for the defaults.</param>
    /// <returns>The same collection, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is <see langword="null"/>.</exception>
    public static IServiceCollection AddClientUi(
        this IServiceCollection services,
        ClientUiOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton(options ?? new ClientUiOptions());
        services.AddSingleton(UiThemes.Dark);

        services.AddSingleton(static _ => new HudRuntime(HudDocuments.Classic));
        services.AddSingleton(static provider => new HudBinder(
            provider.GetRequiredService<HudRuntime>(),
            provider.GetRequiredService<UiTheme>(),
            HudElementIds.RequiredForGameScreen,
            HudTextFallback.Resolve));

        // The focus coordinator is the single object the runtime router and the visual tree share
        // (ADR-041). The router is registered here so the host's input loop resolves the same instance.
        services.AddSingleton<UiFocusCoordinator>();
        services.AddSingleton<IUiFocusCoordinator>(static provider => provider.GetRequiredService<UiFocusCoordinator>());
        services.AddSingleton<IInputFocusSource>(static provider => provider.GetRequiredService<UiFocusCoordinator>());
        services.AddSingleton(static provider => new InputRouter(provider.GetRequiredService<IInputFocusSource>()));

        services.AddSingleton<IClientSessionCommands, UnavailableClientSessionCommands>();
        services.AddSingleton<IItemLabelResolver, EmptyItemLabelResolver>();
        services.AddSingleton<IClientUiEventSource>(EmptyClientUiEventSource.Instance);

        services.AddSingleton<IShellAppearance, AvaloniaShellAppearance>();
        services.AddSingleton<IOverlayViewModelFactory, OverlayViewModelFactory>();
        services.AddSingleton<IScreenFactory, ScreenFactory>();

        // The placeholder owns no device. W8-H replaces this registration with the native host; the
        // screens and the visual tree do not change.
        services.AddSingleton<PlaceholderGameViewportHost>();
        services.AddSingleton<IGameViewportHost>(static provider => provider.GetRequiredService<PlaceholderGameViewportHost>());
        services.AddSingleton<IGameFrameTicker, HostDrivenGameFrameTicker>();

        services.AddSingleton<ShellViewModel>();
        services.AddSingleton<ShellWindow>();

        return services;
    }

    /// <summary>Builds a container with the default UI registrations.</summary>
    /// <param name="options">The UI options, or <see langword="null"/> for the defaults.</param>
    /// <returns>The built provider; the caller owns its disposal.</returns>
    public static ServiceProvider Build(ClientUiOptions? options = null) =>
        new ServiceCollection().AddClientUi(options).BuildServiceProvider();
}
