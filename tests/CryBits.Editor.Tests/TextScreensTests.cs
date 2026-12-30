using Avalonia.Headless;
using Avalonia.Media.Imaging;
using CryBits.Core.Diagnostics;
using CryBits.Editor.Panels.Localization;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Panels.Validation;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>Draws the Rules, Localization and Validation screens of the starter game.</summary>
public sealed class TextScreensTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public Task Screens_draw() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var services = new ServiceCollection();
            services.AddEditors(
                new EditorShellOptions
                {
                    ValidationDebounce = TimeSpan.Zero,
                    RecentProjectsFile = Path.Combine(_game, ".recent"),
                }
            );
            services.AddSingleton<IEditorDialogs>(new FakeEditorDialogs());
            using var provider = services.BuildServiceProvider();
            var editor = provider.GetRequiredService<EditorViewModel>();
            var window = provider.GetRequiredService<ShellWindow>();
            window.Width = 1440;
            window.Height = 900;
            window.Show();
            await editor.OpenProjectAsync(_game, TestContext.Current.CancellationToken);
            var shell = editor.Workspace!;
            AvaloniaTestHost.Pump();

            // One key only the fallback has, and one only the other locale has: a warning and an error.
            var localization = shell.Modules.OfType<LocalizationEditorViewModel>().Single();
            localization.NewEntry.Key = "screen.warning";
            localization.AddEntry();
            localization.SelectedLocale = "pt-BR";
            localization.NewEntry.Key = "screen.error";
            localization.AddEntry();
            AvaloniaTestHost.Pump();

            foreach (var id in (string[])["rules", "localization", "validation"])
            {
                shell.SelectedModule = shell.Modules.Single(module => module.Id == id);
                AvaloniaTestHost.Pump();
                if (shell.SelectedModule is ValidationModuleViewModel validation)
                {
                    Assert.Contains(validation.Problems, static problem => !problem.IsError);
                    validation.Severity = validation.Severities.Single(f => f.Only == DiagnosticSeverity.Error);
                    Assert.All(validation.Problems, static problem => Assert.True(problem.IsError));
                    shell.Checking.SelectedDiagnostic = validation.Problems[0];
                    AvaloniaTestHost.Pump();
                }
                var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                if (Environment.GetEnvironmentVariable("CRYBITS_SCREENSHOTS") is { } folder)
                {
                    frame.Save(Path.Combine(folder, $"editor-screen-{id}.png"), new PngBitmapEncoderOptions());
                }
            }

            window.Close();
        });
}
