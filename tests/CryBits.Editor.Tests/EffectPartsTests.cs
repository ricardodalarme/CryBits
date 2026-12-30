using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Effects;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>The part list of a visual effect.</summary>
public sealed class EffectPartsTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();
    private readonly string _recent = Path.Combine(Path.GetTempPath(), $"crybits-parts-{Guid.NewGuid():N}.txt");

    public void Dispose()
    {
        Directory.Delete(_game, recursive: true);
        File.Delete(_recent);
    }

    [Fact]
    public Task Parts_are_added_moved_removed_and_only_the_selected_one_is_edited() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = Build(out var editor);
            var module = await Open(editor);
            var shell = editor.Workspace!;
            module.SelectedDefinition = module.Definitions.Single(entry => entry.Label == "Fire burst");
            var parts = Assert.IsType<EffectPartsViewModel>(module.Inspector);
            VisualEffectDefinition Effect() => (VisualEffectDefinition)module.Form<VisualEffectDefinition>().Record!;
            var groups = Effect().Particles.Length;
            Assert.Equal(parts.Rows[0].Title, parts.PartTitle);
            parts.Rows.Single(row => row.Title == "Particles 1").SelectCommand.Execute(null);
            Assert.Equal("Particles 1", parts.PartTitle);

            parts.Rows.FirstOrDefault(row => row.Title == "Screen")?.RemoveCommand.Execute(null);
            Assert.Equal(0, Effect().ShakePixels);
            parts.AddPart(EffectPartKind.Screen);
            Assert.Equal(2, Effect().ShakePixels);
            Assert.Equal("Screen", parts.PartTitle);
            Assert.Contains("Flash colour", parts.PartSettings);
            module.EffectPreview.Advance(0);
            Assert.True(module.EffectPreview.Parts.Single(clip => clip.Name == "Shake").IsSelected);

            var first = Effect().Particles[0];
            parts.Rows.Single(row => row.Title == "Particles 1").MoveDownCommand.Execute(null);
            Assert.Equal(first, Effect().Particles[1]);
            Assert.Equal("Particles 2", parts.PartTitle);

            parts.Rows.Single(row => row.Title == "Particles 2").RemoveCommand.Execute(null);
            Assert.Equal(groups - 1, Effect().Particles.Length);
            parts.Rows.Single(row => row.Title == "Screen").RemoveCommand.Execute(null);
            Assert.Equal(0, Effect().ShakePixels);
            Assert.DoesNotContain(parts.Rows, row => row.Title == "Screen");

            shell.UndoCommand.Execute(null);
            Assert.Equal(2, Effect().ShakePixels);
            Assert.Contains(parts.Rows, row => row.Title == "Screen");
        });

    [Fact]
    public Task Clicking_the_time_line_selects_the_part() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = Build(out var editor);
            var module = await Open(editor);
            var shell = editor.Workspace!;
            module.SelectedDefinition = module.Definitions.Single(entry => entry.Label == "Fire burst");
            module.EffectPreview.Advance(0);
            var parts = Assert.IsType<EffectPartsViewModel>(module.Inspector);

            module.EffectPreview.Parts.Single(clip => clip.Name == "Light").Select.Execute(null);

            Assert.Equal(EffectPartKind.Light, parts.Selected?.Kind);
            Assert.Equal("Light", parts.PartTitle);
            Assert.True(module.EffectPreview.Parts.Single(clip => clip.Name == "Light").IsSelected);
        });

    [Fact]
    public Task Looks() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = Build(out var editor);
            var module = await Open(editor);
            var shell = editor.Workspace!;
            module.SelectedDefinition = module.Definitions.Single(entry => entry.Label == "Fire burst");
            module.EffectPreview.Advance(0);
            var window = new ShellWindow
            {
                DataContext = editor,
                Width = 1440,
                Height = 900,
            };
            window.Show();
            module.EffectPreview.Advance(0.2);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            var frame = window.CaptureRenderedFrame();
            var folder = Environment.GetEnvironmentVariable("CRYBITS_SHOTS");
            if (folder is not null)
            {
                frame!.Save(Path.Combine(folder, "parts.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            }

            var view = window
                .GetVisualDescendants()
                .OfType<ItemsControl>()
                .Single(list => Avalonia.Automation.AutomationProperties.GetName(list) == "Effect parts");
            var names = view.GetVisualDescendants()
                .OfType<Button>()
                .Select(Avalonia.Automation.AutomationProperties.GetName)
                .OfType<string>()
                .ToList();
            Assert.Equal(names.Count, names.Distinct().Count());
            window.Close();
        });

    private async Task<DefinitionEditorViewModel> Open(EditorViewModel editor)
    {
        await editor.OpenProjectAsync(_game, TestContext.Current.CancellationToken);
        var shell = editor.Workspace!;
        var module = shell.Modules.OfType<DefinitionEditorViewModel>().Single();
        shell.SelectedModule = module;
        module.SelectedKind = ContentType.Of<VisualEffectDefinition>();
        return module;
    }

    private ServiceProvider Build(out EditorViewModel editor)
    {
        var services = new ServiceCollection();
        services.AddSingleton(
            new EditorShellOptions { ValidationDebounce = TimeSpan.Zero, RecentProjectsFile = _recent }
        );
        services.AddSingleton<IEditorDialogs>(new FakeEditorDialogs());
        services.AddSingleton<EditorViewModel>();
        var provider = services.BuildServiceProvider();
        editor = provider.GetRequiredService<EditorViewModel>();
        return provider;
    }
}
