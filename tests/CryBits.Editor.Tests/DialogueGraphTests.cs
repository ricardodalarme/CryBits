using System.Collections.Immutable;
using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Contracts.Modules;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Agent;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Graph;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Workspace;
using CryBits.Gameplay.Shared.Registration;
using Microsoft.Extensions.DependencyInjection;
using Nox.Avalonia.Graph;

namespace CryBits.Editor.Tests;

/// <summary>A dialogue drawn as a graph: the same edits as the list, unreachable lines and places.</summary>
public sealed class DialogueGraphTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose()
    {
        if (Directory.Exists(_game))
        {
            Directory.Delete(_game, recursive: true);
        }
    }

    [Fact]
    public void Choices_are_added_reconnected_and_removed_as_ordinary_edits()
    {
        var folder = EditorProjects.Open(_game);
        var store = new ProjectFolderStore(folder);
        using var session = new ProjectSession(folder.Snapshot, store, folder.Effects);
        using var module = Module(session);
        var graph = module.DialogueGraph;
        var form = module.DialogueForm;
        var id = form.Id;
        form.Nodes.Single().Text = "Hello.";
        form.Commit();
        graph.Build();

        graph.AddChoice("start");
        graph.AddLineFrom("start", 0, new Point(500, 40));
        var second = graph.Build()[1];
        Assert.Equal(second.Id, Dialogue(session, id).Nodes[0].Choices[0].Next);
        Assert.Equal(second.Id, graph.Build()[0].Ports.Single().Target);
        Assert.Equal(new Point(500, 40), graph.Places[second.Id]);

        graph.Connect("start", 0, null);
        Assert.Null(Dialogue(session, id).Nodes[0].Choices[0].Next);
        Assert.Contains("[ends]", graph.Build()[0].Ports[0].Text, StringComparison.Ordinal);

        session.Undo();
        Assert.Equal(second.Id, graph.Build()[0].Ports[0].Target);
        session.Redo();
        Assert.Null(graph.Build()[0].Ports[0].Target);

        graph.Connect("start", 0, "start");
        Assert.Equal("start", Dialogue(session, id).Nodes[0].Choices[0].Next);

        graph.Select("start");
        graph.Selected!.Choices[0].RemoveCommand.Execute(null);
        Assert.Empty(Dialogue(session, id).Nodes[0].Choices);
        session.Undo();
        graph.Build();
        Assert.Equal("start", graph.SelectedId);
        Assert.Same(form.Nodes[0], graph.Selected);

        graph.AddLine();
        Assert.Equal(3, Dialogue(session, id).Nodes.Length);
        Assert.Same(form.Nodes[2], graph.Selected);

        session.Save();
        var reopened = EditorProjects.Open(_game);
        var saved = reopened.Snapshot.Definitions.Get<DialogueDefinition>().Get(new ContentId<DialogueDefinition>(id));
        Assert.Equal(3, saved.Nodes.Length);
        Assert.Equal("start", saved.Nodes[0].Choices.Single().Next);
    }

    [Fact]
    public void Words_are_edited_on_the_box_and_badges_say_what_an_answer_does()
    {
        var folder = EditorProjects.Open(_game);
        var store = new ProjectFolderStore(folder);
        using var session = new ProjectSession(folder.Snapshot, store, folder.Effects);
        using var module = Module(session);
        var graph = module.DialogueGraph;
        var form = module.DialogueForm;
        form.Nodes.Single().Text = "Hello.";
        form.Commit();
        graph.Build();
        graph.AddChoice("start");

        graph.SetText("start", 0, "Show me your wares.");
        graph.SetText("start", null, "Welcome.");
        graph.Select("start");
        graph.Selected!.Choices[0].OpensShop = true;
        form.Commit();

        var line = graph.Build()[0];
        Assert.Equal("Welcome.", line.EditText);
        Assert.Equal("Show me your wares.", line.Ports[0].EditText);
        Assert.Equal("Shop", Assert.Single(line.Ports[0].Tags).Text);

        session.Undo();
        Assert.Empty(graph.Build()[0].Ports[0].Tags);
        session.Undo();
        Assert.Equal("Hello.", graph.Build()[0].EditText);
    }

    [Fact]
    public void Lines_that_nobody_can_reach_are_marked_and_reported()
    {
        var folder = EditorProjects.Open(_game);
        using var session = new ProjectSession(folder.Snapshot, new ProjectFolderStore(folder), folder.Effects);
        using var module = Module(session);
        var graph = module.DialogueGraph;
        graph.Build();
        graph.AddLine();

        var lost = graph.Build()[1];
        Assert.True(lost.Marked);
        Assert.Contains("never reached", lost.Title, StringComparison.Ordinal);
        Assert.Contains("1 never reached", graph.Summary, StringComparison.Ordinal);
        Assert.Contains(module.EditorDiagnostics, d => d.Code == DefinitionFormIssue.UnreachableLine);

        graph.AddChoice("start");
        graph.Connect("start", 0, lost.Id);
        Assert.False(graph.Build()[1].Marked);
        Assert.DoesNotContain(module.EditorDiagnostics, d => d.Code == DefinitionFormIssue.UnreachableLine);

        // A conversation can start at any line up to the first one that asks for nothing.
        graph.Connect("start", 0, null);
        module.DialogueForm.Nodes[0].ConditionMinLevel = 5;
        module.DialogueForm.Commit();
        Assert.All(graph.Build(), node => Assert.False(node.Marked));
    }

    [Fact]
    public void Places_are_editor_data_that_stays_out_of_the_bundle()
    {
        var folder = EditorProjects.Open(_game);
        var store = new ProjectFolderStore(folder);
        using var session = new ProjectSession(folder.Snapshot, store, folder.Effects);
        using var module = Module(session);
        var graph = module.DialogueGraph;
        var id = module.DialogueForm.Id;
        graph.Build();
        var revision = ContentRevision.New();
        var before = Compile(revision);

        graph.Move("start", new Point(123, 456));

        Assert.True(File.Exists(GraphLayoutStore.FileOf(_game, id)));
        Assert.False(folder.ChangedOutside());
        Assert.Equal(before, Compile(revision));
        Assert.Equal(new Point(123, 456), GraphLayoutStore.Load(_game, id)["start"]);
    }

    [Fact]
    public Task The_save_keys_keep_the_text_of_a_focused_event_box() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var dialogs = new EditorAgentDialogs();
            using var provider = EditorComposition.Build(
                new EditorShellOptions { ValidationDebounce = TimeSpan.FromMilliseconds(20) },
                dialogs
            );
            var editor = provider.GetRequiredService<EditorViewModel>();
            var window = provider.GetRequiredService<ShellWindow>();
            window.Width = 1440;
            window.Height = 900;
            window.Show();
            AvaloniaTestHost.Pump();
            var id = WriteBranchingEvent();
            var agent = new EditorAgent(window, editor, dialogs);
            await agent.OpenAsync(_game, ct);
            var shell = editor.Workspace!;
            await agent.ChooseAsync("Modules", "Definitions", ct);
            await agent.ClickAsync("Events", ct);
            var module = shell.Modules.OfType<DefinitionEditorViewModel>().Single();
            module.SelectedDefinition = module.Definitions.Single(entry => entry.Id == id);
            AvaloniaTestHost.Pump();
            var box = DefinitionScreen.Named<TextBox>(window, "Event name");
            box.Focus();
            box.Text = "Kept by the save keys";
            AvaloniaTestHost.Pump();

            await agent.PressAsync("S", "Meta", ct);
            AvaloniaTestHost.Pump();

            Assert.Equal("Kept by the save keys", module.EventForm.PageBar.Name);
            Assert.False(shell.Checking.IsDirty);
            window.Close();
            AvaloniaTestHost.Pump();
        });

    [Fact]
    public Task A_maker_draws_the_links_with_the_mouse() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var dialogs = new EditorAgentDialogs();
            using var provider = EditorComposition.Build(
                new EditorShellOptions { ValidationDebounce = TimeSpan.FromMilliseconds(20) },
                dialogs
            );
            var editor = provider.GetRequiredService<EditorViewModel>();
            var window = provider.GetRequiredService<ShellWindow>();
            window.Width = 1440;
            window.Height = 900;
            window.Show();
            AvaloniaTestHost.Pump();
            var agent = new EditorAgent(window, editor, dialogs);
            await agent.OpenAsync(_game, ct);
            var shell = editor.Workspace!;
            await agent.ChooseAsync("Modules", "Definitions", ct);
            await agent.ClickAsync("Dialogues", ct);
            await agent.ClickAsync("New definition", ct);
            await agent.ClickAsync("Add choice to start", ct);
            await agent.ClickAsync("Add graph line", ct);

            var snapshot = await agent.ClickAsync("Choice 1 of start", ct);
            Assert.Contains(snapshot.Controls, c => c.Name == "Cancel link");
            snapshot = await agent.ClickAsync("Line node_2", ct);
            Assert.Contains(snapshot.Controls, c =>
                c.Name == "Choice 1 of start" && !c.Text!.Contains("[ends]", StringComparison.Ordinal)
            );
            Assert.DoesNotContain(snapshot.Controls, c => c.Name == "Cancel link");

            await agent.ClickAsync("Choice 1 of start", ct);
            snapshot = await agent.ClickAsync("Link to end", ct);
            Assert.Contains(snapshot.Controls, c =>
                c.Name == "Choice 1 of start" && c.Text!.Contains("[ends]", StringComparison.Ordinal)
            );
            Shot(window, "graph-unreachable");

            // Selecting one line after another shows its form and changes nothing.
            await agent.ClickAsync("Line start", ct);
            var undoable = await agent.ClickAsync("Line node_2", ct);
            Assert.Contains(undoable.Controls, c => c.Name == "Node key" && c.Value == "node_2");
            await agent.ClickAsync("Undo", ct);
            snapshot = await agent.SnapshotAsync(ct);
            Assert.Contains(snapshot.Controls, c =>
                c.Name == "Choice 1 of start" && !c.Text!.Contains("[ends]", StringComparison.Ordinal)
            );
            await agent.ClickAsync("Redo", ct);

            // Typing in the form beside the graph redraws the node.
            await agent.ClickAsync("Line start", ct);
            snapshot = await agent.TypeAsync("Good day.", "Node text", commit: true, ct);
            Assert.Contains(snapshot.Controls, c => c.Name == "Text of start" && c.Text == "Good day.");

            var graph = window.GetVisualDescendants().OfType<GraphView>().Single();

            // Words typed on the box, and a badge, which leaves the control's name alone.
            var model = (DialogueGraph)graph.DataContext!;
            model.Selected!.Choices[0].OpensShop = true;
            Assert.True(graph.BeginEdit("start", 0));
            AvaloniaTestHost.Pump();
            var box = Assert.IsType<TextBox>(window.FocusManager!.GetFocusedElement());
            Assert.Equal("Choice 1 of start", AutomationProperties.GetName(box));
            window.KeyTextInput("Goodbye.");
            Assert.Equal("Goodbye.", box.Text);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            snapshot = await agent.SnapshotAsync(ct);
            Assert.Contains(snapshot.Controls, c => c.Name == "Choice 1 of start");
            Assert.Equal("Goodbye.", model.Selected!.Choices[0].Text);
            Shot(window, "graph-tags");

            // Drag from the choice onto the other line.
            var port = Center(window, "Choice 1 of start");
            var target = Center(window, "Text of node_2");
            Drag(window, port, target);
            snapshot = await agent.SnapshotAsync(ct);
            Assert.Equal("node_2", NextOfStart(shell));

            // Drag from the choice onto empty space: a new line appears there and the choice leads to it.
            var empty = graph
                .TranslatePoint(new Point(graph.Bounds.Width - 60, graph.Bounds.Height - 180), window)!
                .Value;
            Drag(window, Center(window, "Choice 1 of start"), empty);
            snapshot = await agent.SnapshotAsync(ct);
            Assert.Contains(snapshot.Controls, c => c.Name == "Line node_3");
            Assert.Equal("node_3", NextOfStart(shell));

            // Drag a line somewhere else; its place is kept.
            var from = Center(window, "Text of node_2");
            Drag(window, from, from + new Vector(0, 200));
            AvaloniaTestHost.Pump();
            Assert.InRange(Center(window, "Text of node_2").Y - from.Y, 195, 205);
            Assert.Single(Directory.GetFiles(Path.Combine(_game, "editor", "graphs")));

            // Drag the background to scroll, and turn the wheel with Ctrl to zoom.
            var before = Center(window, "Line start");
            var corner = graph.TranslatePoint(new Point(graph.Bounds.Width - 90, 50), window)!.Value;
            Drag(window, corner, corner + new Vector(60, -30));
            Assert.Equal(before + new Vector(60, -30), Center(window, "Line start"));
            var zoom = graph.Zoom;
            window.MouseWheel(corner, new Vector(0, -1), RawInputModifiers.Control);
            AvaloniaTestHost.Pump();
            Assert.True(graph.Zoom < zoom);

            // The panel of the line says what the graph shows.
            var listed = await agent.ClickAsync("Line start", ct);
            Assert.Contains(listed.Controls, c => c.Name == "Choice next node" && c.Value == "node_3");
            Assert.Equal("node_3", NextOfStart(shell));

            await agent.ClickAsync("Fit graph", ct);
            Assert.Equal("node_3", NextOfStart(shell));
            Shot(window, "graph-linked");
            window.Close();
            AvaloniaTestHost.Pump();
        });

    [Fact]
    public Task A_dialogue_of_a_hundred_lines_scrolls_and_zooms() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var dialogs = new EditorAgentDialogs();
            using var provider = EditorComposition.Build(new EditorShellOptions(), dialogs);
            var editor = provider.GetRequiredService<EditorViewModel>();
            var window = provider.GetRequiredService<ShellWindow>();
            window.Width = 1440;
            window.Height = 900;
            window.Show();
            AvaloniaTestHost.Pump();
            WriteBigDialogue();
            var agent = new EditorAgent(window, editor, dialogs);
            await agent.OpenAsync(_game, ct);
            await agent.ChooseAsync("Modules", "Definitions", ct);
            await agent.ClickAsync("Dialogues", ct);
            var watch = Stopwatch.StartNew();
            await agent.ClickAsync(
                "A very long greeting that goes on and on about the weather, the harvest, the old king and the road to the north, so that it cannot possibly fit in three lines of a small box.",
                ct
            );
            var opened = watch.ElapsedMilliseconds;
            var graph = window.GetVisualDescendants().OfType<GraphView>().Single();
            Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b =>
                AutomationProperties.GetName(b) == "Line line_99"
            );
            Shot(window, "graph-100-start");
            await agent.ClickAsync("Line line_0", ct);
            Shot(window, "graph-100-selected");
            await agent.ClickAsync("Close selected line", ct);

            var middle = graph
                .TranslatePoint(new Point(graph.Bounds.Width / 2, graph.Bounds.Height / 2), window)!
                .Value;
            watch.Restart();
            for (var step = 0; step < 100; step++)
            {
                window.MouseWheel(
                    middle,
                    new Vector(0, step % 20 < 10 ? -1 : 1),
                    step % 2 == 0 ? RawInputModifiers.Control : RawInputModifiers.None
                );
                AvaloniaTestHost.Pump();
                using var frame = window.CaptureRenderedFrame();
            }

            var each = watch.ElapsedMilliseconds / 100d;
            TestContext.Current.TestOutputHelper!.WriteLine(
                $"100 lines: opened in {opened} ms, {each} ms for each scroll or zoom frame"
            );
            if (Environment.GetEnvironmentVariable("CRYBITS_SCREENSHOTS") is { } folder)
            {
                File.WriteAllText(Path.Combine(folder, "timing.txt"), $"opened {opened} ms, frame {each} ms\n");
            }

            // Far above what it takes, so a busy machine does not fail it; a rebuild for each frame would.
            Assert.True(each < 100, $"{each} ms for each frame");
            await agent.ClickAsync("Fit graph", ct);
            Shot(window, "graph-100-fit");
            window.Close();
            AvaloniaTestHost.Pump();
        });

    [Fact]
    public Task An_event_page_with_branches_is_seen_as_a_graph() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var dialogs = new EditorAgentDialogs();
            using var provider = EditorComposition.Build(new EditorShellOptions(), dialogs);
            var editor = provider.GetRequiredService<EditorViewModel>();
            var window = provider.GetRequiredService<ShellWindow>();
            window.Width = 1440;
            window.Height = 900;
            window.Show();
            AvaloniaTestHost.Pump();
            var id = WriteBranchingEvent();
            var agent = new EditorAgent(window, editor, dialogs);
            await agent.OpenAsync(_game, ct);
            var shell = editor.Workspace!;
            await agent.ChooseAsync("Modules", "Definitions", ct);
            await agent.ClickAsync("Events", ct);
            var module = shell.Modules.OfType<DefinitionEditorViewModel>().Single();
            module.SelectedDefinition = module.Definitions.Single(entry => entry.Id == id);
            var snapshot = await agent.ClickAsync("Command graph view", ct);

            // Each command is one box, named by its line in the list; branches lead to their own commands
            // and meet again at what follows.
            var nodes = module.EventForm.CommandList.Graph();
            var test = nodes.Single(node => node.Title == "If");
            var after = nodes.Single(node => node.Text.Contains("Farewell", StringComparison.Ordinal));
            Assert.Equal(["then", "else"], test.Ports.Select(port => port.Text));
            var then = nodes.Single(node => node.Id == test.Ports[0].Target);
            Assert.Contains("Welcome back", then.Text, StringComparison.Ordinal);
            Assert.Equal(after.Id, then.Ports.Single().Target);
            var ask = nodes.Single(node => node.Id == test.Ports[1].Target);
            Assert.Equal("Ask", ask.Title);
            Assert.Equal(after.Id, ask.Ports[1].Target);
            Assert.Equal(
                1,
                module.EventForm.CommandList.Lines.Count(line => line.Text.Contains("Then", StringComparison.Ordinal))
            );

            // A click on a box selects the command, whose fields are beside the graph.
            await agent.ClickAsync("Fit commands", ct);
            await agent.ClickAsync($"Line {after.Id}", ct);
            Assert.Equal(
                int.Parse(after.Id, System.Globalization.CultureInfo.InvariantCulture),
                module.EventForm.CommandList.LineIndex
            );
            Assert.Contains(
                "Farewell",
                module.EventForm.CommandList.Lines[module.EventForm.CommandList.LineIndex].Text,
                StringComparison.Ordinal
            );
            var graph = window.GetVisualDescendants().OfType<GraphView>().Single(view => view.IsEffectivelyVisible);
            graph.BringIntoView();
            await agent.ClickAsync("Fit commands", ct);
            Shot(window, "graph-event");

            window.Close();
            AvaloniaTestHost.Pump();
        });

    private Guid WriteBranchingEvent()
    {
        var folder = EditorProjects.Open(_game);
        using var session = new ProjectSession(folder.Snapshot, new ProjectFolderStore(folder), folder.Effects);
        var edits = new List<WorkspaceEdit>();
        var locale = folder.Snapshot.Localization.FallbackLocale;
        LocalizationKey Say(string key, string words)
        {
            edits.Add(new SetLocalizationEdit(locale, new LocalizationKey(key), words));
            return new LocalizationKey(key);
        }

        var id = Guid.CreateVersion7();
        edits.Add(
            new AddDefinitionEdit<EventDefinition>(
                new EventDefinition
                {
                    Id = new ContentId<EventDefinition>(id),
                    Name = Say("event.graph.name", "Gatekeeper"),
                    Pages =
                    [
                        new EventPage
                        {
                            Commands =
                            [
                                new IfCommand(
                                    [],
                                    [
                                        new SayCommand(
                                            Say(
                                                "event.graph.back",
                                                "Welcome back, friend. The gate has missed you for a long, long time."
                                            )
                                        ),
                                    ],
                                    [
                                        new ChoicesCommand(
                                            Say("event.graph.ask", "Do you want to pass?"),
                                            [
                                                new EventChoice(
                                                    Say("event.graph.yes", "Yes"),
                                                    [],
                                                    [new WaitCommand(10)]
                                                ),
                                                new EventChoice(Say("event.graph.no", "No"), [], []),
                                            ]
                                        ),
                                    ]
                                ),
                                new SayCommand(Say("event.graph.bye", "Farewell.")),
                            ],
                        },
                    ],
                }
            )
        );
        session.ApplyAll(edits);
        session.Save();
        return id;
    }

    private void WriteBigDialogue()
    {
        var folder = EditorProjects.Open(_game);
        using var session = new ProjectSession(folder.Snapshot, new ProjectFolderStore(folder), folder.Effects);
        var edits = new List<WorkspaceEdit>();
        var locale = folder.Snapshot.Localization.FallbackLocale;
        LocalizationKey Say(string key, string words)
        {
            edits.Add(new SetLocalizationEdit(locale, new LocalizationKey(key), words));
            return new LocalizationKey(key);
        }

        var nodes = Enumerable
            .Range(0, 100)
            .Select(line => new DialogueNode
            {
                Key = $"line_{line}",
                Text = Say(
                    $"dialogue.big.{line}.text",
                    line == 0
                        ? "A very long greeting that goes on and on about the weather, the harvest, the old king and the road to the north, so that it cannot possibly fit in three lines of a small box."
                        : $"Line number {line} of the story."
                ),
                Choices =
                [
                    .. Enumerable
                        .Range(0, line == 0 ? 8 : line % 4)
                        .Select(choice => new DialogueChoice
                        {
                            Text = Say(
                                $"dialogue.big.{line}.{choice}",
                                choice == 0
                                    ? "Tell me everything you know about the road to the north, please"
                                    : $"Answer {choice}"
                            ),
                            Next = (line * 3) + choice + 1 is var next && next < 97 ? $"line_{next}" : null,
                        }),
                ],
            })
            .ToImmutableArray();
        edits.Add(
            new AddDefinitionEdit<DialogueDefinition>(
                new DialogueDefinition
                {
                    Id = new ContentId<DialogueDefinition>(Guid.CreateVersion7()),
                    Name = LocalizationKey.Empty,
                    Nodes = nodes,
                }
            )
        );
        session.ApplyAll(edits);
        session.Save();
    }

    private DefinitionEditorViewModel Module(IProjectSession session)
    {
        var module = new DefinitionEditorViewModel(session, projectFolder: () => _game)
        {
            SelectedKind = ContentType.Of<DialogueDefinition>(),
        };
        module.StartNew();
        return module;
    }

    private static DialogueDefinition Dialogue(ProjectSession session, Guid id)
    {
        Assert.True(session.TryGetDraftSnapshot(out var draft));
        return draft.Definitions.Get<DialogueDefinition>().Get(new ContentId<DialogueDefinition>(id));
    }

    private ContentHash Compile(ContentRevision revision)
    {
        var result = ContentCompiler.Compile(
            new ContentCompileRequest(
                _game,
                Path.Combine(_game, "assets"),
                revision,
                ContentSchemaVersion.Current,
                Effects: ModuleFolder.LoadContent(_game, new RpgShared()).Effects,
                ModuleDefinitionTypes: ModuleFolder.LoadContent(_game, new RpgShared()).DefinitionTypes
            )
        );
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return result.BundleHash;
    }

    private static string? NextOfStart(ShellViewModel shell) =>
        shell.Modules.OfType<DefinitionEditorViewModel>().Single().DialogueForm.Nodes[0].Choices[0].Next.Id;

    private static Point Center(Window window, string name)
    {
        var control = window
            .GetVisualDescendants()
            .OfType<Control>()
            .Single(c => c.IsEffectivelyVisible && AutomationProperties.GetName(c) == name);
        return control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
    }

    private static void Drag(Window window, Point from, Point to)
    {
        window.MouseMove(from, RawInputModifiers.None);
        window.MouseDown(from, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(from + ((to - from) / 2), RawInputModifiers.LeftMouseButton);
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        window.MouseUp(to, MouseButton.Left, RawInputModifiers.None);
        AvaloniaTestHost.Pump();
        AvaloniaTestHost.Pump();
    }

    private static void Shot(Window window, string name)
    {
        AvaloniaTestHost.Pump();
        if (Environment.GetEnvironmentVariable("CRYBITS_SCREENSHOTS") is { } folder)
        {
            using var frame = window.CaptureRenderedFrame();
            frame?.Save(Path.Combine(folder, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }
    }
}
