using CryBits.Editor.Audio;
using CryBits.Editor.Panels.Definitions.Kinds;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Play;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Workspace;
using CryBits.Processes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CryBits.Editor;

/// <summary>
/// The composition root for the editor shell.
/// </summary>
/// <remarks>
/// Registration is explicit and constructor based. There is no service locator: a view model receives
/// its ports through its constructor, and the only objects the application resolves are the shell
/// window and the editor view model.
/// </remarks>
public static class EditorComposition
{
    /// <summary>Registers the shell, its services, and its view models.</summary>
    /// <param name="services">The service collection to fill.</param>
    /// <param name="options">The shell options.</param>
    /// <returns>The same collection, for chaining.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static IServiceCollection AddEditors(this IServiceCollection services, EditorShellOptions options) =>
        AddEditors(services, options, dialogs: null);

    /// <summary>Registers the shell with a chosen blocking-interaction port.</summary>
    /// <param name="services">The service collection to fill.</param>
    /// <param name="options">The shell options.</param>
    /// <param name="dialogs">The dialogs, or <see langword="null"/> for the Avalonia dialogs.</param>
    /// <returns>The same collection, for chaining.</returns>
    public static IServiceCollection AddEditors(
        this IServiceCollection services,
        EditorShellOptions options,
        IEditorDialogs? dialogs
    )
    {
        services.AddSingleton(options);
        services.AddSingleton(dialogs ?? new AvaloniaEditorDialogs());
        services.AddSingleton<IEditorPlayService>(provider => new EditorPlayService(
            provider.GetRequiredService<EditorShellOptions>().Play ?? new EditorPlayOptions(),
            new SystemProcessRunner(),
            new EditorPlayGameBuilder()
        ));
        services.TryAddSingleton<IAudioOutput, OpenAlOutput>();
        DefinitionKindCatalog.Register(services);
        services.AddSingleton<EditorViewModel>();
        services.AddSingleton<ShellWindow>();

        return services;
    }

    /// <summary>Builds a container with the default editor registrations.</summary>
    /// <param name="options">The shell options.</param>
    /// <returns>The built provider; the caller owns its disposal.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public static ServiceProvider Build(EditorShellOptions options) =>
        new ServiceCollection().AddEditors(options).BuildServiceProvider();

    /// <summary>Builds a container with a chosen blocking-interaction port.</summary>
    /// <param name="options">The shell options.</param>
    /// <param name="dialogs">The dialogs.</param>
    /// <returns>The built provider; the caller owns its disposal.</returns>
    public static ServiceProvider Build(EditorShellOptions options, IEditorDialogs dialogs) =>
        new ServiceCollection().AddEditors(options, dialogs).BuildServiceProvider();

    /// <summary>Builds a container with the desktop defaults.</summary>
    /// <returns>The built provider; the caller owns its disposal.</returns>
    public static ServiceProvider Build() => Build(EditorShellOptions.Default);
}
