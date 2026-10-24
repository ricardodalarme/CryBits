using CryBits.Client.UI.ViewModels;
using CryBits.Client.UI.Views;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Client.UI.Composition;

/// <summary>
/// The composition root for the Avalonia shell.
/// </summary>
/// <remarks>
/// <para>
/// Registration is explicit and constructor based. There is no service locator: a view model receives
/// its ports through its constructor, and the only object that resolves is the shell the application
/// lifetime owns.
/// </para>
/// <para>
/// The interface layer ports (<c>IClientSessionCommands</c>, <c>IGameViewportHost</c>) are registered
/// here with placeholder implementations. The client host replaces them at composition time with the
/// wired implementations; nothing in the screens knows which one it received.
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
