using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using CryBits.Editor.Panels.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor;

/// <summary>
/// The Avalonia application: theme host and composition-root entry point for the editors.
/// </summary>
/// <remarks>
/// The application owns no workspace state. It loads the XAML and hands the desktop lifetime the shell
/// window resolved from <see cref="EditorComposition"/>; the window owns the shell view model.
/// </remarks>
public sealed class App : Application
{
    /// <inheritdoc />
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        if (
            ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
            && !Environment.GetCommandLineArgs().Contains("--agent", StringComparer.Ordinal)
        )
        {
            var services = EditorComposition.Build();
            var window = services.GetRequiredService<ShellWindow>();
            var editor = services.GetRequiredService<EditorViewModel>();
            var requested = desktop.Args?.FirstOrDefault(static argument =>
                !argument.StartsWith('-', StringComparison.Ordinal)
            );
            window.Opened += async (_, _) => await editor.StartAsync(requested);
            desktop.MainWindow = window;
            desktop.Exit += (_, _) => services.Dispose();

            if (OperatingSystem.IsMacOS())
            {
                MacDockIcon.Apply();
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
