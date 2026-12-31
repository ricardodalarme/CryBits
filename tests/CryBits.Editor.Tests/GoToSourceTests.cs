using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Diagnostics;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Ui.Problems;
using CryBits.Editor.Ui.Reveal;
using CryBits.Editor.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

public sealed class GoToSourceTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Theory]
    [InlineData("The field 'pages[0].commands[0].conditions' is bad", "pages[0].commands[0].conditions")]
    [InlineData("The field 'music' is empty.", "music")]
    [InlineData("The shop prices for 'Iron sword' must not be negative.", null)]
    public void A_message_names_its_field(string message, string? expected) =>
        Assert.Equal(
            expected,
            ValidationPath.In(message) is { } path
                ? string.Join(
                    '.',
                    path.Steps.Select(static step => step.Index is { } i ? $"{step.Name}[{i}]" : step.Name)
                )
                : null
        );

    [Fact]
    public Task An_event_problem_opens_its_page_line_and_condition() =>
        Show<EventDefinition>(
            async (module, window) =>
            {
                module.StartNew();
                var form = module.EventForm;
                AvaloniaTestHost.Pump();
                Add(window, "Page condition", "Any");
                Add(window, "Page condition row 1 Of these", "Level");
                Add(window, "Page condition row 1 Of these", "Level");
                form.CommandList.NewKindIndex = form.CommandList.CommandKinds.ToList().IndexOf("If");
                form.CommandList.AddLineCommand.Execute(null);
                form.PageBar.AddPageCommand.Execute(null);
                AvaloniaTestHost.Pump();

                var group = await Reveal(module, window, "The condition at 'pages[0].conditions[0].conditions[1]' x");
                Assert.Equal(0, form.PageBar.PageIndex);
                Assert.Contains("row 2", group, StringComparison.Ordinal);

                var branch = await Reveal(module, window, "The condition at 'pages[0].commands[0].conditions[0]' x");
                Assert.Equal(0, form.CommandList.LineIndex);
                Assert.Contains("Condition row 1", branch, StringComparison.Ordinal);
                Assert.DoesNotContain("Page condition", branch, StringComparison.Ordinal);

                var picture = await Reveal(module, window, "The field 'pages[1].picture' must name a texture.");
                Assert.Equal(1, form.PageBar.PageIndex);
                Assert.Equal("Page picture", picture);
            }
        );

    [Fact]
    public Task An_item_problem_focuses_the_part_of_its_effect() =>
        Show<ItemDefinition>(
            async (module, window) =>
            {
                module.StartNew();
                AvaloniaTestHost.Pump();
                var shown = await Reveal(
                    module,
                    window,
                    "The field 'effects[1].chancePercent' must be between 0 and 100."
                );
                Assert.Equal("(nothing)", shown);
                Assert.Equal("(nothing)", await Reveal(module, window, "The field 'nothing.here' is wrong."));
                var price = await Reveal(module, window, "The field 'price' is wrong.");
                Assert.Contains("Price", price, StringComparison.OrdinalIgnoreCase);
            }
        );

    [Fact]
    public Task A_map_setting_problem_focuses_the_setting_from_the_panel() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var services = new ServiceCollection();
            services.AddEditors(new EditorShellOptions { RecentProjectsFile = Path.Combine(_game, ".recent") });
            services.AddSingleton<IEditorDialogs>(new FakeEditorDialogs());
            using var provider = services.BuildServiceProvider();
            var editor = provider.GetRequiredService<EditorViewModel>();
            var window = provider.GetRequiredService<ShellWindow>();
            window.Show();
            await editor.OpenProjectAsync(_game, ct);
            var shell = editor.Workspace!;
            AvaloniaTestHost.Pump();
            var map = EditorProjects.Open(_game).Snapshot.Maps.Items.First().Definition.Id;

            shell.Checking.Navigate(
                new DiagnosticItemViewModel(
                    new Diagnostic("test", DiagnosticSeverity.Error, "The field 'music' is wrong.", "map"),
                    DocumentPath.Map(map)
                )
            );
            AvaloniaTestHost.Pump();
            AvaloniaTestHost.Pump();

            var focused = Assert.IsAssignableFrom<Control>(window.FocusManager!.GetFocusedElement());
            Assert.Contains(focused.GetSelfAndVisualAncestors().OfType<Control>(), static control =>
                AutomationProperties.GetName(control)?.Contains("Music", StringComparison.Ordinal) == true
            );
        });

    [Fact]
    public Task A_dialogue_problem_selects_the_line_and_the_choice() =>
        Show<DialogueDefinition>(
            async (module, window) =>
            {
                module.StartNew();
                var form = module.DialogueForm;
                form.Nodes[0].AddChoiceCommand.Execute(null);
                form.Nodes[0].AddChoiceCommand.Execute(null);
                AvaloniaTestHost.Pump();
                var choice = form.Nodes[0].Choices[1];
                module.DialogueGraph.Select(form.Nodes[0].Key);
                form.Nodes[0].SelectedChoice = choice;
                AvaloniaTestHost.Pump();
                Add(window, "Choice condition", "Level");
                form.Nodes[0].SelectedChoice = form.Nodes[0].Choices[0];
                module.DialogueGraph.Select(null);

                var shown = await Reveal(
                    module,
                    window,
                    "The condition at 'nodes[0].choices[1].conditions[0]' is bad."
                );

                Assert.Same(choice, form.Nodes[0].SelectedChoice);
                Assert.Contains("Choice condition", shown, StringComparison.Ordinal);
            }
        );

    private static void Add(Window window, string list, string kind)
    {
        var add = DefinitionScreen.Named<Button>(window, $"Add {list}");
        add.Flyout!.ShowAt(add);
        AvaloniaTestHost.Pump();
        DefinitionScreen.Press((Avalonia.Visual)((Flyout)add.Flyout).Content!, $"Add {list}: {kind}");
        add.Flyout.Hide();
        AvaloniaTestHost.Pump();
    }

    // The automation name of what was revealed, or of what is focused inside it.
    private static async Task<string> Reveal(DefinitionEditorViewModel module, Window window, string message)
    {
        var path = ValidationPath.In(message)!;
        window.FocusManager!.Focus(null);
        foreach (var old in window.GetVisualDescendants().OfType<Control>())
        {
            old.Classes.Remove("revealed");
        }

        module.RevealField(path);
        AvaloniaTestHost.Pump();
        await FieldReveal.ShowAsync(window, path);
        AvaloniaTestHost.Pump();
        var revealed = window
            .GetVisualDescendants()
            .OfType<Control>()
            .FirstOrDefault(static c => c.Classes.Contains("revealed"));
        if (revealed is null)
        {
            return "(nothing)";
        }

        var focused = window.FocusManager.GetFocusedElement() as Control;
        var name = focused
            ?.GetSelfAndVisualAncestors()
            .OfType<Control>()
            .Select(AutomationProperties.GetName)
            .FirstOrDefault(static candidate => !string.IsNullOrEmpty(candidate));
        TestContext.Current.TestOutputHelper!.WriteLine(
            $"{message} => {revealed.GetType().Name} {AutomationProperties.GetName(revealed)} focus {focused?.GetType().Name} {name}"
        );
        return name ?? AutomationProperties.GetName(revealed) ?? revealed.GetType().Name;
    }

    private async Task Show<T>(Func<DefinitionEditorViewModel, Window, Task> act)
    {
        await AvaloniaTestHost.RunAsync(async () =>
        {
            var folder = EditorProjects.Open(_game);
            using var session = new ProjectSession(folder.Snapshot, new ProjectFolderStore(folder), folder.Effects);
            using var module = new DefinitionEditorViewModel(session);
            module.SelectedKind = ContentType.Of(typeof(T));
            var window = new Window
            {
                Content = new DefinitionModuleView { DataContext = module },
                Width = 1440,
                Height = 900,
            };
            window.Show();
            AvaloniaTestHost.Pump();
            await act(module, window);
            window.FocusManager!.Focus(null);
            AvaloniaTestHost.Pump();
            window.Close();
            AvaloniaTestHost.Pump();
        });
    }
}
