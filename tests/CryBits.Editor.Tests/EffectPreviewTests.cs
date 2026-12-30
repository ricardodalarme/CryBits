using Avalonia.Controls;
using Avalonia.Headless;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Effects;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Workspace;
using CryBits.Rendering.DrawLists;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>The live preview beside the effect form. Time is stepped by hand.</summary>
public sealed class EffectPreviewTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();
    private readonly string _recent = Path.Combine(Path.GetTempPath(), $"crybits-effects-{Guid.NewGuid():N}.txt");

    public void Dispose()
    {
        Directory.Delete(_game, recursive: true);
        File.Delete(_recent);
    }

    [Fact]
    public Task Looking_at_effects_plays_them_and_changes_nothing() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = Build(out var editor);
            var module = await OpenEffects(editor);
            var shell = editor.Workspace!;
            var preview = module.EffectPreview;

            foreach (var entry in module.Definitions.ToArray())
            {
                module.SelectedDefinition = entry;
                preview.Advance(0.02);
                preview.Advance(0.1);
                var frame = preview.BuildFrame(380, 300);
                Assert.NotNull(frame);
                Assert.NotEmpty(frame.DrawList.Commands.OfType<DrawSprite>());
                Assert.NotEmpty(preview.Parts);
                Assert.NotEmpty(preview.UsedBy);
            }

            Assert.False(shell.Checking.IsDirty);
        });

    [Fact]
    public Task A_change_shows_at_once_from_the_start_and_is_drawn_the_same_every_time() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = Build(out var editor);
            var module = await OpenEffects(editor);
            var shell = editor.Workspace!;
            var preview = module.EffectPreview;
            module.SelectedDefinition = module.Definitions.Single(entry => entry.Label == "Fire burst");
            preview.Advance(0);
            preview.Advance(0.1);
            Assert.Contains("Spell: ", string.Join('\n', preview.UsedBy), StringComparison.Ordinal);
            var before = preview.BuildFrame(380, 300)!.DrawList.Commands.ToArray();
            Assert.Equal(before, preview.BuildFrame(380, 300)!.DrawList.Commands.ToArray());

            module.Form<VisualEffectDefinition>().SetValue("LightRadius", 9);
            preview.Advance(0.1);

            Assert.Equal(0, preview.Time);
            preview.BackgroundIndex = (int)EffectBackground.Night;
            preview.Time = 100;
            Assert.False(preview.IsPlaying);
            Assert.NotEqual(before.Length, preview.BuildFrame(380, 300)!.DrawList.Commands.Count());
        });

    [Fact]
    public Task It_repeats_or_stops_at_the_end() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = Build(out var editor);
            var preview = (await OpenEffects(editor)).EffectPreview;
            preview.Advance(0);

            preview.Advance((preview.Length + 100) / 1000d);
            Assert.True(preview.IsPlaying);
            preview.Advance(5);
            Assert.Equal(0, preview.Time);

            preview.Repeat = false;
            preview.Advance(20);
            Assert.False(preview.IsPlaying);
            Assert.Equal(preview.Length, preview.Time);
            preview.PlayPauseCommand.Execute(null);
            Assert.True(preview.IsPlaying);
            Assert.Equal(0, preview.Time);
        });

    [Fact]
    public Task A_preset_and_a_copy_are_new_effects_that_undo_and_reopen() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            using var provider = Build(out var editor);
            var module = await OpenEffects(editor);
            var shell = editor.Workspace!;
            var before = module.Definitions.Count;

            module.SelectedPreset = EffectPreset.All.Single(preset => preset.Name == "Ice burst");
            module.NewFromPresetCommand.Execute(null);
            Assert.Equal("Ice burst", module.SelectedDefinition?.Label);
            module.NewFromPresetCommand.Execute(null);
            Assert.Equal("Ice burst 2", module.SelectedDefinition?.Label);
            shell.UndoCommand.Execute(null);
            module.SelectedDefinition = module.Definitions.Single(entry => entry.Label == "Ice burst");
            module.DuplicateCommand.Execute(null);
            Assert.Equal("Ice burst copy", module.SelectedDefinition?.Label);
            Assert.Equal(before + 2, module.Definitions.Count);
            module.EffectPreview.Advance(0);
            Assert.NotEmpty(module.EffectPreview.BuildFrame(380, 300)!.DrawList.Commands.OfType<DrawQuad>());

            shell.UndoCommand.Execute(null);
            Assert.Equal(before + 1, module.Definitions.Count);
            await shell.Projects.SaveCommand.ExecuteAsync();
            await editor.OpenProjectAsync(_game, ct);
            shell = editor.Workspace!;
            module = shell.Modules.OfType<DefinitionEditorViewModel>().Single();
            module.SelectedKind = ContentType.Of<VisualEffectDefinition>();

            module.Search = "ice b";
            Assert.Contains(module.Definitions, entry => entry.Label == "Ice burst");
            Assert.True(module.Definitions.Count <= 2);
        });

    [Fact]
    public Task Every_preset_is_a_valid_effect() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = Build(out var editor);
            var module = await OpenEffects(editor);
            var shell = editor.Workspace!;

            foreach (var preset in EffectPreset.All)
            {
                module.SelectedPreset = preset;
                module.NewFromPresetCommand.Execute(null);
            }

            await shell.Projects.SaveCommand.ExecuteAsync();

            Assert.False(shell.Checking.IsDirty);
            Assert.Equal(0, shell.Checking.ErrorCount);
        });

    [Fact]
    public Task With_the_slider_on_screen_it_still_repeats() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = Build(out var editor);
            var preview = (await OpenEffects(editor)).EffectPreview;
            preview.Advance(0);
            var window = new Window
            {
                Content = new EffectPreviewView { DataContext = preview },
                Width = 400,
                Height = 900,
            };
            window.Show();
            AvaloniaTestHost.Pump();

            // Into the pause after the end, where the slider is already full.
            preview.Advance((preview.Length + 100) / 1000d);
            AvaloniaTestHost.Pump();

            Assert.True(preview.IsPlaying);
            Assert.Equal(preview.Length, preview.Time);
            preview.Advance(5);
            AvaloniaTestHost.Pump();
            Assert.True(preview.IsPlaying);
            Assert.True(preview.Time < preview.Length);
            window.Close();
        });

    [Fact]
    public Task The_screen_shows_the_form_and_the_preview() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = Build(out var editor);
            var module = await OpenEffects(editor);
            var shell = editor.Workspace!;
            module.SelectedDefinition = module.Definitions.Single(entry => entry.Label == "Level up");
            module.EffectPreview.BackgroundIndex = (int)EffectBackground.Map;
            var window = new ShellWindow
            {
                DataContext = editor,
                Width = 1440,
                Height = 900,
            };
            window.Show();
            module.EffectPreview.Advance(0);
            module.EffectPreview.Time = 350;
            AvaloniaTestHost.Pump();

            using var frame = window.CaptureRenderedFrame();
            if (Environment.GetEnvironmentVariable("CRYBITS_SCREENSHOTS") is { } folder)
            {
                frame!.Save(Path.Combine(folder, "effects.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            }

            Assert.NotNull(frame);
            window.Close();
        });

    private async Task<DefinitionEditorViewModel> OpenEffects(EditorViewModel editor)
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
