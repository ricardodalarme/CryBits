using Avalonia.Headless;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Definitions.Events;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Workspace;
using CryBits.Rendering.Cutscenes;
using CryBits.Rendering.DrawLists;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>The step rows and time line of the cutscene form. Time is stepped by hand.</summary>
public sealed class CutsceneEditorTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();
    private readonly string _recent = Path.Combine(Path.GetTempPath(), $"crybits-scenes-{Guid.NewGuid():N}.txt");

    public void Dispose()
    {
        Directory.Delete(_game, recursive: true);
        File.Delete(_recent);
    }

    [Fact]
    public Task Steps_are_rows_that_keep_their_texts_when_one_moves_or_is_added() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = Build(out var editor);
            var module = await Open(editor);
            var shell = editor.Workspace!;
            var form = module.Form<CutsceneDefinition>();
            var before = ((CutsceneDefinition)form.Record!).Steps;
            var rows = (PropertyGridListValue)form.GetValue("Steps")!;

            // The last step put first, then a new one after all of them.
            var kind = form.Field("Steps").ListColumns!.ToList().FindIndex(column => column.Name == "Kind");
            var moved = rows.Rows.Skip(rows.Rows.Count - 1).Concat(rows.Rows.Take(rows.Rows.Count - 1)).ToList();
            var added = new PropertyGridListRow([
                .. form.Field("Steps").ListColumns!.Select(column => column.DefaultValue),
            ]);
            added.Values[kind] = form.Field("Steps")
                .ListColumns![kind]
                .Options!.Single(option => option.ToString() == "Shake");
            form.SetValue("Steps", new PropertyGridListValue([.. moved, added]));

            var after = ((CutsceneDefinition)form.Record!).Steps;
            Assert.Equal([before[^1], .. before[..^1]], after[..^1]);
            Assert.IsType<ShakeStep>(after[^1]);
        });

    [Fact]
    public Task The_time_line_shows_the_scene_and_moves_a_step_to_the_moment() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = Build(out var editor);
            var module = await Open(editor);
            var shell = editor.Workspace!;
            var preview = module.CutscenePreview;
            var window = new ShellWindow
            {
                DataContext = editor,
                Width = 1440,
                Height = 900,
            };
            window.Show();
            preview.Advance(0);
            preview.Time = 100;
            AvaloniaTestHost.Pump();

            Assert.Equal("The Eye Below", preview.Heading);
            Assert.NotEmpty(preview.BuildFrame(420, 230)!.DrawList.Commands.OfType<DrawSprite>());
            using (var frame = window.CaptureRenderedFrame())
            {
                if (Environment.GetEnvironmentVariable("CRYBITS_SCREENSHOTS") is { } folder)
                {
                    frame!.Save(
                        Path.Combine(folder, "cutscene.png"),
                        new Avalonia.Media.Imaging.PngBitmapEncoderOptions()
                    );
                }
            }

            Assert.False(shell.Checking.IsDirty);

            preview.SelectedClip = preview.Steps[1];
            preview.Time = 40;
            preview.StartHereCommand.Execute(null);
            preview.Advance(0);

            var scene = (CutsceneDefinition)module.Form<CutsceneDefinition>().Record!;
            Assert.Equal(40, scene.Steps[1].At);
            Assert.Equal(40d / CutsceneStage.TicksPerSecond, preview.Steps[1].Start.TotalSeconds, 3);
            Assert.True(shell.Checking.IsDirty);
            window.Close();
        });

    [Fact]
    public Task An_event_can_play_a_cutscene() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = Build(out var editor);
            var module = await Open(editor);
            var shell = editor.Workspace!;
            module.SelectedKind = ContentType.Of<EventDefinition>();
            module.SelectedDefinition = module.Definitions.First();
            var form = module.EventForm;
            var before = form.CommandList.Lines.Count;

            form.CommandList.NewKindIndex = form.CommandList.CommandKinds.ToList().IndexOf("Cutscene");
            form.CommandList.AddLineCommand.Execute(null);
            form.Command.References.SceneEveryTime = true;

            Assert.Equal(before + 1, form.CommandList.Lines.Count);
            Assert.Equal(0, form.Command.References.SceneIndex);
            Assert.True(form.Command.References.SceneEveryTime);
            Assert.Contains(form.CommandList.Lines, line =>
                line.Text.Contains("Cutscene The Eye Below wakes", StringComparison.Ordinal)
            );
        });

    [Fact]
    public Task Typing_in_the_rows_of_a_new_scene_keeps_one_key_for_each_text() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = Build(out var editor);
            var module = await Open(editor);
            var shell = editor.Workspace!;
            module.NewCommand.Execute(null);
            var form = module.Form<CutsceneDefinition>();
            var columns = form.Field("Steps").ListColumns!.ToList();
            int At(string name) => columns.FindIndex(column => column.Name == name);
            var blank = new PropertyGridListRow([.. columns.Select(column => column.DefaultValue)]);
            blank.Values[At("Kind")] = columns[At("Kind")].Options!.Single(option => option.ToString() == "Title");

            // As the list control does it: every change copies the rows it last handed over.
            var held = new PropertyGridListValue([blank]);
            form.SetValue("Steps", held);
            foreach (
                var (column, typed) in new[]
                {
                    ("Heading", "One"),
                    ("Heading", "Two"),
                    ("Subtitle", "Three"),
                    ("Heading", "Four"),
                }
            )
            {
                var rows = held.Rows.Select(row => new PropertyGridListRow([.. row.Values])).ToList();
                rows[0].Values[At(column)] = typed;
                held = new PropertyGridListValue(rows);
                form.SetValue("Steps", held);
            }

            var title = Assert.IsType<TitleStep>(Assert.Single(((CutsceneDefinition)form.Record!).Steps));
            Assert.Equal("list.one.heading", title.Text.Value);
            Assert.Equal("list.three.subtitle", title.Subtitle.Value);
        });

    [Fact]
    public Task A_new_event_keeps_the_typed_name_when_its_trigger_is_set() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = Build(out var editor);
            var module = await Open(editor);
            var shell = editor.Workspace!;
            module.SelectedKind = ContentType.Of<EventDefinition>();
            module.NewCommand.Execute(null);

            module.EventForm.PageBar.Name = "Cave scene";
            module.EventForm.PageSettings.TriggerIndex = (int)EventTrigger.Enter;

            Assert.Equal("Cave scene", module.EventForm.PageBar.Name);
            Assert.Equal("Cave scene", module.SelectedDefinition?.Label);
        });

    private async Task<DefinitionEditorViewModel> Open(EditorViewModel editor)
    {
        await editor.OpenProjectAsync(_game, TestContext.Current.CancellationToken);
        var shell = editor.Workspace!;
        var module = shell.Modules.OfType<DefinitionEditorViewModel>().Single();
        shell.SelectedModule = module;
        module.SelectedKind = ContentType.Of<CutsceneDefinition>();
        module.SelectedDefinition = module.Definitions.First();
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
