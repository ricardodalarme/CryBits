using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Validation;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Rendering;
using CryBits.Editor.Workspace;

namespace CryBits.Editor.Tests;

/// <summary>Events built in the event editor must be what the project folder gives back.</summary>
public sealed class EventEditorTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public async Task An_event_is_built_saved_changed_and_removed_across_reopening()
    {
        var events = Events().Count;
        Guid id = default;

        await Edit(module =>
        {
            module.StartNew();
            var form = module.EventForm;
            form.Name = "Old well";
            Add(form, "Say");
            form.Text = "Something glitters down there.";
            Add(form, "Choices");
            form.LineIndex = form.Lines.Count - 2;
            form.Text = "Climb down";
            Add(form, "Wait");
            form.Ticks = 15;
            form.AddPageCommand.Execute(null);
            form.TriggerIndex = (int)EventTrigger.Enter;
            form.Blocks = false;
            id = form.Id;
        });

        var created = Assert.Single(Events(), e => e.Id.Value == id);
        Assert.Equal(events + 1, Events().Count);
        Assert.Equal(2, created.Pages.Length);
        Assert.Equal(EventTrigger.Enter, created.Pages[1].Trigger);
        var question = Assert.IsType<ChoicesCommand>(created.Pages[0].Commands[1]);
        Assert.Equal(15, Assert.IsType<WaitCommand>(Assert.Single(question.Choices[0].Commands)).Ticks);
        Assert.Equal("Climb down", Text(question.Choices[0].Text));
        Assert.Equal(
            "Something glitters down there.",
            Text(Assert.IsType<SayCommand>(created.Pages[0].Commands[0]).Text)
        );

        await Edit(module =>
        {
            Select(module, id);
            var form = module.EventForm;
            form.LineIndex = 0;
            form.MoveLineDownCommand.Execute(null);
            form.LineIndex = 0;
            form.RemoveLineCommand.Execute(null);
            form.PageIndex = 1;
            form.RemovePageCommand.Execute(null);
        });

        var changed = Assert.Single(Events(), e => e.Id.Value == id);
        Assert.IsType<SayCommand>(Assert.Single(Assert.Single(changed.Pages).Commands));

        await Edit(module =>
        {
            Select(module, id);
            module.Delete();
        });

        Assert.Equal(events, Events().Count);
    }

    [Fact]
    public async Task A_shop_and_a_scene_are_built_and_reopen_as_made()
    {
        Guid id = default;

        await Edit(module =>
        {
            module.StartNew();
            var form = module.EventForm;
            form.HoldsPlayer = true;
            Add(form, "Open shop");
            form.ShopIndex = 0;
            Add(form, "Walk");
            form.WhoIndex = 1;
            form.WayIndex = 2;
            form.Tiles = 4;
            Add(form, "Face");
            Add(form, "Music");
            form.MusicIndex = 1;
            Add(form, "Show effect");
            form.VisualIndex = 0;
            form.PlaceIndex = 2;
            Add(form, "Spawn NPC");
            form.NpcIndex = 0;
            form.Count = 3;
            Add(form, "Remove NPC");
            Add(form, "Hide NPC");
            Add(form, "Show NPC");
            id = form.Id;
        });

        var page = Assert.Single(Assert.Single(Events(), e => e.Id.Value == id).Pages);
        Assert.True(page.HoldsPlayer);
        Assert.False(Assert.IsType<ShopCommand>(page.Commands[0]).Shop.IsEmpty);
        var walk = Assert.IsType<WalkCommand>(page.Commands[1]);
        Assert.False(walk.Npc.IsEmpty);
        Assert.Equal((Direction.Left, 4), (walk.Direction, walk.Tiles));
        Assert.Equal(new FaceCommand(default, Direction.None), page.Commands[2]);
        Assert.False(Assert.IsType<MusicCommand>(page.Commands[3]).Music.IsEmpty);
        var visual = Assert.IsType<VisualCommand>(page.Commands[4]);
        Assert.False(visual.AtEvent || visual.Npc.IsEmpty || visual.Visual.IsEmpty);
        var spawn = Assert.IsType<SpawnNpcCommand>(page.Commands[5]);
        Assert.Equal(3, spawn.Count);
        Assert.False(spawn.Npc.IsEmpty);
        Assert.IsType<RemoveNpcCommand>(page.Commands[6]);
        Assert.True(Assert.IsType<HideNpcCommand>(page.Commands[7]).Hidden);
        Assert.False(Assert.IsType<HideNpcCommand>(page.Commands[8]).Hidden);
    }

    [Fact]
    public async Task Commands_about_the_character_are_built_and_reopen_as_made()
    {
        Guid id = default;

        await Edit(module =>
        {
            module.StartNew();
            var form = module.EventForm;
            Add(form, "Change look");
            Add(form, "Set title");
            form.Text = "Bell ringer";
            Add(form, "Name colour");
            form.NameColor = "#3366CC";
            Add(form, "Give quest");
            Add(form, "Finish quest");
            id = form.Id;
        });

        var commands = Assert.Single(Assert.Single(Events(), e => e.Id.Value == id).Pages).Commands;
        Assert.False(Assert.IsType<LookCommand>(commands[0]).Look.IsEmpty);
        Assert.Equal("Bell ringer", Text(Assert.IsType<TitleCommand>(commands[1]).Title));
        Assert.Equal(new LookTint(0x33, 0x66, 0xCC), Assert.IsType<NameColorCommand>(commands[2]).Color);
        Assert.False(Assert.IsType<QuestCommand>(commands[3]).Finish);
        Assert.True(Assert.IsType<QuestCommand>(commands[4]).Finish);

        await Edit(module =>
        {
            Select(module, id);
            var form = module.EventForm;
            form.LineIndex = 1;
            form.Text = string.Empty;
            form.LineIndex = 2;
            form.NameColor = string.Empty;
        });

        commands = Assert.Single(Assert.Single(Events(), e => e.Id.Value == id).Pages).Commands;
        Assert.True(Assert.IsType<TitleCommand>(commands[1]).Title.IsEmpty);
        Assert.Null(Assert.IsType<NameColorCommand>(commands[2]).Color);
    }

    [Fact]
    public async Task A_level_up_event_is_made_without_placing_it()
    {
        Guid id = default;

        await Edit(module =>
        {
            module.StartNew();
            var form = module.EventForm;
            form.TriggerIndex = (int)EventTrigger.ItemGained;
            form.AboutIndex = 1;
            Add(form, "Notice");
            form.Text = "Found it";
            id = form.Id;
        });

        var page = Assert.Single(Assert.Single(Events(), e => e.Id.Value == id).Pages);
        Assert.Equal(EventTrigger.ItemGained, page.Trigger);
        Assert.NotEmpty(page.About);

        await Edit(module =>
        {
            Select(module, id);
            module.EventForm.TriggerIndex = (int)EventTrigger.LevelUp;
        });

        page = Assert.Single(Assert.Single(Events(), e => e.Id.Value == id).Pages);
        Assert.Equal((EventTrigger.LevelUp, string.Empty), (page.Trigger, page.About));
    }

    [Fact]
    public async Task A_chat_command_is_made_with_its_help_values_and_wait()
    {
        Guid id = default;

        await Edit(module =>
        {
            module.StartNew();
            var form = module.EventForm;
            form.TriggerIndex = (int)EventTrigger.ChatCommand;
            form.CommandName = "/House";
            form.CommandHelp = "Go back to the village";
            form.CommandValues = "amount, who";
            form.Cooldown = 60;
            Add(form, "Notice");
            form.Text = "Off you go";
            id = form.Id;
        });

        var page = Assert.Single(Assert.Single(Events(), e => e.Id.Value == id).Pages);
        Assert.Equal(("house", 60), (page.About, page.CooldownSeconds));
        Assert.Equal(["amount", "who"], page.Values);
        Assert.Equal("Go back to the village", Text(page.Help));
    }

    [Fact]
    public void Sounds_and_music_are_named_by_their_files()
    {
        var images = new EditorAssetImageSource();
        images.Open(_game);
        var folder = EditorProjects.Open(_game);

        var heard = folder
            .Snapshot.Assets.Items.Where(static asset => asset.Kind is AssetKind.Sound or AssetKind.Music)
            .ToList();

        Assert.NotEmpty(heard);
        Assert.All(heard, asset => Assert.NotNull(images.NameOf(asset.Id)));
    }

    [Fact]
    public void An_emptied_repeat_is_refused_and_can_be_filled_again()
    {
        var folder = EditorProjects.Open(_game);
        using var session = new ProjectSession(folder.Snapshot, new ProjectFolderStore(folder), folder.Effects);
        using var module = Module(session);
        module.StartNew();
        var form = module.EventForm;
        Add(form, "Repeat");
        var header = form.Lines[1];

        form.LineIndex = 2;
        form.RemoveLineCommand.Execute(null);
        Assert.Contains(Problems(session), message => message.Contains("repeats nothing", StringComparison.Ordinal));

        form.LineIndex = 1;
        Add(form, "Break");

        Assert.Equal(3, form.Lines.Count);
        Assert.IsType<BreakCommand>(
            Assert.Single(Assert.IsType<RepeatCommand>(Assert.Single(form.Definition!.Pages[0].Commands)).Commands)
        );
        // The rows stay the same objects, so a click that commits a text box still lands on its line.
        Assert.Same(header, form.Lines[1]);
    }

    private static IEnumerable<string> Problems(ProjectSession session) =>
        session.TryGetDraftSnapshot(out var draft)
            ? ContentValidator.Validate(draft).Diagnostics.Select(static diagnostic => diagnostic.Message)
            : [];

    [Fact]
    public async Task Looking_at_events_changes_nothing()
    {
        var folder = EditorProjects.Open(_game);
        using var session = new ProjectSession(folder.Snapshot, new ProjectFolderStore(folder), folder.Effects);
        using var module = Module(session);

        foreach (var entry in module.Definitions.ToList())
        {
            module.SelectedDefinition = entry;
            var form = module.EventForm;
            for (var page = 0; page < form.Pages.Count; page++)
            {
                form.PageIndex = page;
                for (var line = 0; line < form.Lines.Count; line++)
                {
                    form.LineIndex = line;
                    // The controls write back what they show.
                    form.Text = form.Text;
                    form.Conditions = form.Conditions;
                    form.Effects = form.Effects;
                    form.ShopIndex = form.ShopIndex;
                    form.WhoIndex = form.WhoIndex;
                    form.WayIndex = form.WayIndex;
                    form.Tiles = form.Tiles;
                    form.MusicIndex = form.MusicIndex;
                    form.VisualIndex = form.VisualIndex;
                    form.PlaceIndex = form.PlaceIndex;
                }

                form.PageConditions = form.PageConditions;
                form.HoldsPlayer = form.HoldsPlayer;
                form.PictureIndex = form.PictureIndex;
                form.Name = form.Name;
            }
        }

        Assert.Empty(session.Diff().Changes);
        await Task.CompletedTask;
    }

    private static void Add(EventEditorForm form, string kind)
    {
        form.NewKindIndex = form.CommandKinds.ToList().IndexOf(kind);
        form.AddLineCommand.Execute(null);
    }

    private static DefinitionEditorViewModel Module(ProjectSession session)
    {
        var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = ContentType.Of<EventDefinition>();
        return module;
    }

    private static void Select(DefinitionEditorViewModel module, Guid id) =>
        module.SelectedDefinition = module.Definitions.Single(entry => entry.Id == id);

    private async Task Edit(Action<DefinitionEditorViewModel> act)
    {
        var folder = EditorProjects.Open(_game);
        using var session = new ProjectSession(folder.Snapshot, new ProjectFolderStore(folder), folder.Effects);
        using var module = Module(session);
        act(module);
        var saved = await session.SaveAsync(TestContext.Current.CancellationToken);
        Assert.True(
            saved.Outcome == SaveOutcome.Saved,
            string.Join(
                "; ",
                ContentValidator
                    .Validate(session.TryGetDraftSnapshot(out var draft) ? draft : folder.Snapshot)
                    .Diagnostics.Select(static d => d.Message)
            )
        );
    }

    private IReadOnlyList<EventDefinition> Events() =>
        [.. EditorProjects.Open(_game).Snapshot.Definitions.Events.Items];

    private string Text(Content.Localization.LocalizationKey key) =>
        EditorProjects.Open(_game).Snapshot.Localization.TryGet(key, out var value) ? value : key.Value;

    [Fact]
    public void A_custom_game_command_is_added_edited_and_described()
    {
        var vocabulary = ContentVocabulary.BuiltIn.Register<TestCustomCommand>("test.custom");
        var folder = EditorProjects.Open(_game);
        using var session = new ProjectSession(folder.Snapshot, new ProjectFolderStore(folder), vocabulary);
        using var module = Module(session);
        module.StartNew();
        var form = module.EventForm;

        Assert.Contains("test.custom", form.CommandKinds);
        Add(form, "test.custom");

        Assert.True(form.HasCustomFields);
        Assert.Contains("test.custom", form.Lines[0].Text, StringComparison.Ordinal);
        Assert.DoesNotContain("End", form.Lines[0].Text, StringComparison.Ordinal);

        form.CustomFields.Single(static f => f.Path == "Note").Value = "hello";
        form.CustomFields.Single(static f => f.Path == "Count").Value = "4";

        var saved = Assert.IsType<TestCustomCommand>(Assert.Single(form.Definition!.Pages[0].Commands));
        Assert.Equal(("hello", 4), (saved.Note, saved.Count));
        Assert.Contains("Note=hello", form.Lines[0].Text, StringComparison.Ordinal);
        Assert.Contains("Count=4", form.Lines[0].Text, StringComparison.Ordinal);
    }

    private sealed record TestCustomCommand(string Note = "", int Count = 1) : EventCommand;
}
