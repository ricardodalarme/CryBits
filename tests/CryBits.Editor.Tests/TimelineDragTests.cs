using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Ui.Timeline;
using CryBits.Editor.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>Dragging and arrow keys on the timelines change the definition, one step of undo at a time.</summary>
public sealed class TimelineDragTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    private static TimelineClip Clip(double start, double length, TimelineEdit? edit = null, string name = "a") =>
        new(name, name, start, length, "", TimelineTone.Neutral, false, new(() => { })) { Edit = edit };

    [Fact]
    public void A_dragged_clip_sticks_to_edges_rounds_to_steps_and_stays_in_limits()
    {
        var edit = new TimelineEdit(0, 80, 0, 60, static (_, _) => { });
        var moved = Clip(10, 20, edit);
        var timeline = new TimelineViewModel(static _ => { }) { Step = 5, ShowsPosition = false };
        timeline.Show([new TimelineTrack("t", [moved, Clip(50, 10, name: "b")])], 100, static t => $"{t}");

        Assert.Equal(30, timeline.MoveTo(moved, 19, 2));
        Assert.Equal(25, timeline.MoveTo(moved, 13, 1));
        Assert.Equal(23, timeline.MoveTo(moved, 13, 0));
        Assert.Equal(80, timeline.MoveTo(moved, 500, 1));
        Assert.Equal(40, timeline.ResizeTo(moved, 19, 2));
        Assert.Equal(0, timeline.ResizeTo(moved, -500, 0));
    }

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

            var button = Button(window, preview.Steps[1].Name);
            Drag(window, button, 4, 60);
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

            button = Button(window, preview.Steps[1].Name);
            button.Focus();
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
            var clip = preview.Parts.Single(part => part.Name == "Particles 1");

            clip.Edit!.Commit(clip.Start, clip.Length - 100);

            var after = Effect().Particles[0];
            Assert.Equal(before.EmitMs - 100, after.EmitMs);
            Assert.Equal(before.StartMs, after.StartMs);
            shell.Undo();
            Assert.Equal(before.EmitMs, Effect().Particles[0].EmitMs);
        });

    private static void Drag(Window window, Control control, double fromX, double pixels)
    {
        var from = control.TranslatePoint(new Point(fromX, control.Bounds.Height / 2), window)!.Value;
        var to = from + new Point(pixels, 0);
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        window.MouseUp(to, MouseButton.Left);
        AvaloniaTestHost.Pump();
    }

    private static Button Button(Window window, string name) =>
        window
            .GetVisualDescendants()
            .OfType<Button>()
            .Single(found => found.DataContext is TimelineClip && AutomationProperties.GetName(found) == name);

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
