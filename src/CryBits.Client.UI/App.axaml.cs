using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using CryBits.Client.UI.Composition;
using CryBits.Client.UI.Theme;
using CryBits.Client.UI.Views;
using CryBits.UI.Theme;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Client.UI;

/// <summary>
/// The Avalonia application: theme host and composition-root entry point.
/// </summary>
/// <remarks>
/// <para>
/// The application owns no gameplay state. It loads the XAML, projects the theme tokens into resources, and
/// hands the desktop lifetime one window resolved from <see cref="ClientUiComposition"/>. The visual tree and
/// the client runtime stay separated by the typed view models.
/// </para>
/// <para>
/// Theme resources are applied after the XAML load so every <c>DynamicResource</c> reference resolves from
/// <see cref="UiThemes"/> data rather than from a literal in a view.
/// </para>
/// </remarks>
public sealed class App : Application
{
    /// <inheritdoc />
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        UiThemeResources.Apply(this, UiThemes.Dark);
    }

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            ServiceProvider services = ClientUiComposition.Build();
            desktop.MainWindow = services.GetRequiredService<ShellWindow>();
            desktop.Exit += (_, _) => services.Dispose();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
