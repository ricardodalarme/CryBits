using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using CryBits.Client.UI.Composition;
using CryBits.Client.UI.Views;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Client.UI;

/// <summary>
/// The Avalonia application: theme host and composition-root entry point.
/// </summary>
/// <remarks>
/// The application owns no gameplay state. It resolves the shell from the DI container built by
/// <see cref="ClientUiComposition"/> and hands the desktop lifetime one window, so the visual tree and
/// the client runtime stay separated by the typed view models.
/// </remarks>
public sealed class App : Application
{
    private ServiceProvider? _services;

    /// <summary>The services the shell was resolved from, or <see langword="null"/> before startup.</summary>
    /// <remarks>
    /// Exposed for the headless host, which builds its own container and needs a disposal handle.
    /// Product code resolves services through constructors, never through this property.
    /// </remarks>
    public IServiceProvider? Services => _services;

    /// <inheritdoc />
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _services = ClientUiComposition.Build();
            desktop.MainWindow = _services.GetRequiredService<ShellWindow>();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
