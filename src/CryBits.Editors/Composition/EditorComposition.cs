using CryBits.Content.Client;
using CryBits.Editors.Services;
using CryBits.Editors.ViewModels;
using CryBits.Editors.Views;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editors.Composition;

/// <summary>
/// The composition root for the editor shell.
/// </summary>
/// <remarks>
/// Registration is explicit and constructor based. There is no service locator: a view model receives
/// its ports through its constructor, and the only objects the application resolves are the shell
/// window and the shell view model.
/// </remarks>
public static class EditorComposition
{
    /// <summary>Registers the shell, its services, and its view models.</summary>
    /// <param name="services">The service collection to fill.</param>
    /// <param name="options">The shell options.</param>
    /// <returns>The same collection, for chaining.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static IServiceCollection AddEditors(
        this IServiceCollection services,
        EditorShellOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.AddSingleton(options);
        services.AddSingleton<IContentServiceGateway>(
            _ => new ContentServiceGateway(
                new ContentClientOptions
                {
                    Address = options.ServiceAddress,
                    Token = options.Token,
                }));
        services.AddSingleton<IEditorWorkspaceSessionFactory, EditorWorkspaceSessionFactory>();
        services.AddSingleton<IAssetPayloadStore, EditorAssetPayloadStore>();
        services.AddSingleton<IEditorDialogs, AvaloniaEditorDialogs>();
        services.AddSingleton<ShellViewModel>();
        services.AddSingleton<ShellWindow>();

        return services;
    }

    /// <summary>Builds a container with the default editor registrations.</summary>
    /// <param name="options">The shell options.</param>
    /// <returns>The built provider; the caller owns its disposal.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public static ServiceProvider Build(EditorShellOptions options) =>
        new ServiceCollection().AddEditors(options).BuildServiceProvider();

    /// <summary>Builds a container with the desktop defaults.</summary>
    /// <returns>The built provider; the caller owns its disposal.</returns>
    public static ServiceProvider Build() => Build(EditorShellOptions.Default);
}
