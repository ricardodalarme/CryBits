using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Validation;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Workspace;

namespace CryBits.Editor.Tests;

/// <summary>All, any and none groups hold conditions of their own, to any depth.</summary>
public sealed class ConditionGroupTests : IDisposable
{
    private const string List = "Page condition";
    private const string Outer = List + " row 1 Of these";
    private const string Inner = Outer + " row 1 Of these";
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public Task Nested_groups_are_built_undone_saved_and_shown_again() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            Guid id = default;
            await Edit(null, (session, module, window) =>
            {
                Add(window, List, "Any");
                Add(window, Outer, "None");
                Add(window, Inner, "Level");
                Add(window, Inner, "Level");
                DefinitionScreen.Press(window, $"Remove {Inner} row 2");
                Add(window, Outer, "Level");
                AssertNested(module.EventForm.Definition!, inner: 1);
                session.Undo();
                AvaloniaTestHost.Pump();
                var outer = Assert.IsType<AnyCondition>(Assert.Single(Page(module.EventForm.Definition!)));
                Assert.Single(outer.Conditions);
                session.Redo();
                AvaloniaTestHost.Pump();
                AssertNested(module.EventForm.Definition!, inner: 1);
                AssertUniqueNames(window);
                id = module.EventForm.Id;
            });

            await Edit(id, (session, module, window) =>
            {
                AssertNested(module.EventForm.Definition!, inner: 1);
                // Shown controls write back what they read, so opening changes nothing.
                Assert.Empty(session.Diff().Changes);
                DefinitionScreen.Named<Button>(window, $"Remove {Inner} row 1");
                AssertUniqueNames(window);
            });
        });

    [Fact]
    public Task A_problem_inside_a_group_names_its_row() =>
        AvaloniaTestHost.RunAsync(() => Edit(null, (session, module, window) =>
            {
                Add(window, List, "Any");
                Add(window, Outer, "Level");
                Add(window, Outer, "Has item");
                Assert.True(session.TryGetDraftSnapshot(out var draft));
                Assert.Contains(ContentValidator.Validate(draft).Diagnostics, static problem =>
                    problem.Message.Contains("pages[0].conditions[0].conditions[1]' (in Any)", StringComparison.Ordinal)
                );
                session.Undo();
                AvaloniaTestHost.Pump();
            }));

    [Fact]
    public Task A_branch_takes_a_group_in_the_narrow_command_panel() =>
        AvaloniaTestHost.RunAsync(() => Edit(null, (_, module, window) =>
            {
                var form = module.EventForm;
                form.CommandList.NewKindIndex = form.CommandList.CommandKinds.ToList().IndexOf("If");
                form.CommandList.AddLineCommand.Execute(null);
                AvaloniaTestHost.Pump();
                DefinitionScreen.Press(window, "Remove Condition row 1");
                Add(window, "Condition", "None");
                Add(window, "Condition row 1 Of these", "Level");
                AvaloniaTestHost.Screenshot(window, "condition-groups-branch");
                var branch = Assert.IsType<IfCommand>(Assert.Single(form.Definition!.Pages[0].Commands));
                var none = Assert.IsType<NoneCondition>(Assert.Single(branch.Conditions));
                Assert.IsType<LevelCondition>(Assert.Single(none.Conditions));
            }));

    private static void AssertNested(EventDefinition definition, int inner)
    {
        var any = Assert.IsType<AnyCondition>(Assert.Single(Page(definition)));
        Assert.Equal(2, any.Conditions.Length);
        var none = Assert.IsType<NoneCondition>(any.Conditions[0]);
        Assert.Equal(inner, none.Conditions.Length);
        Assert.IsType<LevelCondition>(none.Conditions[0]);
        Assert.IsType<LevelCondition>(any.Conditions[1]);
    }

    private static System.Collections.Immutable.ImmutableArray<Condition> Page(EventDefinition definition) =>
        definition.Pages[0].Conditions;

    private static void AssertUniqueNames(Window window)
    {
        var names = window
            .GetVisualDescendants()
            .OfType<Control>()
            .Where(static control => control is Button or ComboBox or TextBox or NumericUpDown)
            .Where(static control => control.IsEffectivelyVisible && control.TemplatedParent is not NumericUpDown)
            .Select(AutomationProperties.GetName)
            .Where(static name => name?.Contains(List, StringComparison.Ordinal) == true)
            .ToArray();
        Assert.Equal(names.Distinct().Count(), names.Length);
    }

    private static void Add(Window window, string list, string kind)
    {
        var add = DefinitionScreen.Named<Button>(window, $"Add {list}");
        add.Flyout!.ShowAt(add);
        AvaloniaTestHost.Pump();
        DefinitionScreen.Press((Visual)((Flyout)add.Flyout).Content!, $"Add {list}: {kind}");
        add.Flyout.Hide();
        AvaloniaTestHost.Pump();
    }

    private async Task Edit(Guid? id, Action<ProjectSession, DefinitionEditorViewModel, Window> act)
    {
        var folder = EditorProjects.Open(_game);
        using var session = new ProjectSession(folder.Snapshot, new ProjectFolderStore(folder), folder.Effects);
        using var module = new DefinitionEditorViewModel(session);
        module.SelectedKind = Content.Catalogs.ContentType.Of<EventDefinition>();
        if (id is { } existing)
        {
            module.SelectedDefinition = module.Definitions.Single(entry => entry.Id == existing);
        }
        else
        {
            module.StartNew();
            module.EventForm.PageBar.Name = "Guarded door";
        }

        var window = new Window
        {
            Content = new DefinitionModuleView { DataContext = module },
            Width = 1440,
            Height = 900,
        };
        window.Show();
        AvaloniaTestHost.Pump();
        act(session, module, window);
        AvaloniaTestHost.Screenshot(window, "condition-groups");
        window.Close();
        var saved = await session.SaveAsync(TestContext.Current.CancellationToken);
        Assert.Equal(id is null ? SaveOutcome.Saved : SaveOutcome.NothingToSave, saved.Outcome);
    }
}
