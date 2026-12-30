using Avalonia;
using Avalonia.Styling;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>Dark is the default, and the chosen theme is remembered.</summary>
public sealed class ThemeSwitchTests : IDisposable
{
    private readonly string _project = StarterGameCopy.Create();
    private readonly string _folder = Directory.CreateTempSubdirectory("crybits-theme").FullName;

    public void Dispose()
    {
        Directory.Delete(_project, recursive: true);
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public Task The_light_theme_is_remembered_by_the_next_editor() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var options = new EditorShellOptions { PreferencesFile = Path.Combine(_folder, "preferences.json") };
            var application = Application.Current!;
            try
            {
                using (var first = EditorComposition.Build(options))
                {
                    var shell = first.GetRequiredService<ShellViewModel>();
                    Assert.False(shell.Theme.IsLight);
                    shell.Theme.IsLight = true;
                    Assert.Equal(ThemeVariant.Light, application.ActualThemeVariant);
                }

                application.RequestedThemeVariant = ThemeVariant.Dark;
                using var second = EditorComposition.Build(options);
                var window = second.GetRequiredService<ShellWindow>();
                var reopened = second.GetRequiredService<ShellViewModel>();
                Assert.True(reopened.Theme.IsLight);
                Assert.Equal(ThemeVariant.Light, application.ActualThemeVariant);

                window.Width = 1440;
                window.Height = 900;
                window.Show();
                await reopened.Projects.OpenProjectAsync(_project);
                foreach (var module in reopened.Modules)
                {
                    reopened.SelectedModule = module;
                    AvaloniaTestHost.Pump();
                    AvaloniaTestHost.Screenshot(window, "light-" + module.Title);
                }

                window.Close();
            }
            finally
            {
                application.RequestedThemeVariant = ThemeVariant.Dark;
            }
        });
}
