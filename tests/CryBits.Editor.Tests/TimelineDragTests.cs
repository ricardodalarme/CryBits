using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Editor.Panels.Agent;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Workspace;
using Microsoft.Extensions.DependencyInjection;
using Nox.Avalonia.Timeline;

namespace CryBits.Editor.Tests;

/// <summary>Dragging and arrow keys on the timelines change the definition, one step of undo at a time.</summary>
public sealed class TimelineDragTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public Task Dragging_a_step_moves_it_as_one_step_of_undo_and_arrows_do_too() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = Build(out var editor);
            var module = await Open(editor, ContentType.Of<CutsceneDefinition>());
            var shell = editor.Workspace!;
            var preview = module.CutscenePreview;
            var window = Show(editor);
            preview.Advance(0);
            AvaloniaTestHost.Pump();
            CutsceneStep Step() => ((CutsceneDefinition)module.Form<CutsceneDefinition>().Record!).Steps[1];
            var before = Step();
            var agent = new EditorAgent(window, editor, new EditorAgentDialogs());
            await agent.ClickAsync(preview.Steps[2].Id, TestContext.Current.CancellationToken);
            Assert.Equal(2, preview.SelectedStep);
            preview.Time = 0;
            AvaloniaTestHost.Pump();

            var view = View(window, preview.Steps[1].Id);
            Drag(window, view, 60);
            preview.Advance(0);
            AvaloniaTestHost.Pump();
            var dragged = Step();
            Assert.True(dragged.At > before.At);
            Assert.Equal(before.Duration, dragged.Duration);
            Assert.Equal(1, preview.SelectedStep);

            shell.Undo();
            preview.Advance(0);
            AvaloniaTestHost.Pump();
            Assert.Equal(before.At, Step().At);

            View(window, preview.Steps[1].Id).Focus();
            window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.Shift);
            preview.Advance(0);
            AvaloniaTestHost.Pump();
            Assert.Equal(before.Duration + 3, Step().Duration);
            window.Close();
        });

    [Fact]
    public Task Resizing_particles_changes_how_long_they_keep_coming() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = Build(out var editor);
            var module = await Open(editor, ContentType.Of<VisualEffectDefinition>());
            var shell = editor.Workspace!;
            module.SelectedDefinition = module.Definitions.Single(entry => entry.Label == "Level up");
            var preview = module.EffectPreview;
            preview.Advance(0);
            VisualEffectDefinition Effect() => (VisualEffectDefinition)module.Form<VisualEffectDefinition>().Record!;
            var before = Effect().Particles[0];
            var clip = preview.Parts.Single(part => part.Id == "Particles 1");
            var track = preview.Tracks.Single(row => row.Id == "Particles");
            void Change(int start, int length) =>
                preview.ChangeCommand.Execute(
                    new TimelineChange(
                        clip,
                        track,
                        clip.Start + TimeSpan.FromMilliseconds(start),
                        clip.Length + TimeSpan.FromMilliseconds(length)
                    )
                );

            Change(0, -100);
            Assert.Equal(before.EmitMs - 100, Effect().Particles[0].EmitMs);
            Assert.Equal(before.StartMs, Effect().Particles[0].StartMs);
            shell.Undo();
            Assert.Equal(before.EmitMs, Effect().Particles[0].EmitMs);

            // Dragging the start keeps the end, and is one step to undo.
            preview.Advance(0);
            Change(40, -40);
            Assert.Equal(before.StartMs + 40, Effect().Particles[0].StartMs);
            Assert.Equal(before.EmitMs - 40, Effect().Particles[0].EmitMs);
            shell.Undo();
            Assert.Equal(before.StartMs, Effect().Particles[0].StartMs);
            Assert.Equal(before.EmitMs, Effect().Particles[0].EmitMs);
        });

    [Fact]
    public Task The_start_of_a_light_moves_both_of_its_fields_in_one_step_of_undo() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = Build(out var editor);
            var module = await Open(editor, ContentType.Of<VisualEffectDefinition>());
            var shell = editor.Workspace!;
            module.SelectedDefinition = module.Definitions.Single(entry => entry.Label == "Fire burst");
            var preview = module.EffectPreview;
            preview.Advance(0);
            VisualEffectDefinition Effect() => (VisualEffectDefinition)module.Form<VisualEffectDefinition>().Record!;
            var before = Effect();
            var clip = preview.Parts.Single(part => part.Id == "Light");

            preview.ChangeCommand.Execute(
                new TimelineChange(
                    clip,
                    preview.Tracks.Single(row => row.Id == "Light"),
                    clip.Start + TimeSpan.FromMilliseconds(30),
                    clip.Length - TimeSpan.FromMilliseconds(30)
                )
            );

            Assert.Equal(before.LightStartMs + 30, Effect().LightStartMs);
            Assert.Equal(before.LightMs - 30, Effect().LightMs);
            shell.Undo();
            Assert.Equal(before.LightStartMs, Effect().LightStartMs);
            Assert.Equal(before.LightMs, Effect().LightMs);
        });

    private static void Drag(Window window, Control control, double pixels)
    {
        // From the middle of the block: its ends resize.
        var from = control
            .TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!
            .Value;
        var to = from + new Point(pixels, 0);
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        window.MouseUp(to, MouseButton.Left);
        AvaloniaTestHost.Pump();
    }

    private static TimelineClipView View(Window window, string name) =>
        window
            .GetVisualDescendants()
            .OfType<TimelineClipView>()
            .Single(found => AutomationProperties.GetName(found) == name);

    private static ShellWindow Show(EditorViewModel editor)
    {
        var window = new ShellWindow
        {
            DataContext = editor,
            Width = 1440,
            Height = 900,
        };
        window.Show();
        return window;
    }

    private async Task<DefinitionEditorViewModel> Open(EditorViewModel editor, ContentType kind)
    {
        await editor.OpenProjectAsync(_game, TestContext.Current.CancellationToken);
        var shell = editor.Workspace!;
        var module = shell.Modules.OfType<DefinitionEditorViewModel>().Single();
        shell.SelectedModule = module;
        module.SelectedKind = kind;
        module.SelectedDefinition = module.Definitions.First();
        return module;
    }

    private static ServiceProvider Build(out EditorViewModel editor)
    {
        var provider = EditorComposition.Build(
            new EditorShellOptions { ValidationDebounce = TimeSpan.Zero },
            new FakeEditorDialogs()
        );
        editor = provider.GetRequiredService<EditorViewModel>();
        return provider;
    }
}
