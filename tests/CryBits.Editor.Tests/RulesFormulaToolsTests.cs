using System.Globalization;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using CryBits.Content.Formulas;
using CryBits.Content.Pipeline.Session;
using CryBits.Editor.Panels.Agent;
using CryBits.Editor.Panels.Rules;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Ui.Controls;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>Verifies the Rules screen's damage formula completions, live errors, test box, and level curve graph.</summary>
public sealed class RulesFormulaToolsTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    /// <summary>Completions filter by the trailing word and insert cleanly into the formula.</summary>
    [Fact]
    public void Completions_filter_and_insert_into_damage_formula()
    {
        var rules = new RulesEditorViewModel(NewSession()) { Formula = { Input = "base + str" } };

        Assert.Contains(rules.Formula.Completions, c => c.Name == "strength");

        var strength = rules.Formula.Completions.First(c => c.Name == "strength");
        rules.Formula.Insert(strength.Name);

        Assert.Equal("base + strength", rules.Formula.Input);
        Assert.False(rules.Formula.HasError);
    }

    /// <summary>The test box reads the target's own numbers, and answers every name the check accepts.</summary>
    [Fact]
    public void Test_values_read_the_target_and_answer_every_name()
    {
        var rules = new RulesEditorViewModel(NewSession())
        {
            Tester =
            {
                Level = 7,
                TargetLevel = 3,
                TargetAgility = 21,
            },
            Formula = { Input = "target.level * 100 + target.agility" },
        };
        Assert.Equal("321", rules.Tester.ResultText);

        rules.Formula.Input = "endurance";
        Assert.Equal("10", rules.Tester.ResultText);

        var names = FormulaCompletions
            .BuiltIn.Where(completion => completion.Kind == FormulaCompletionKind.Variable)
            .Select(completion => completion.Name)
            .SelectMany(name =>
                name.Contains('.', StringComparison.Ordinal) ? [name] : new[] { name, $"target.{name}" }
            );
        foreach (var name in names)
        {
            rules.Formula.Input = $"1000000 + {name}";
            Assert.False(rules.Formula.HasError, name);
            Assert.True(long.Parse(rules.Tester.ResultText, CultureInfo.InvariantCulture) >= 1000000, name);
        }
    }

    /// <summary>Misspelled names, syntax errors, test box, level curve, and staging work end to end.</summary>
    [Fact]
    public Task Formula_tools_validate_preview_graph_and_stage() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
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
            window.Show();

            await editor.OpenProjectAsync(_game, ct);
            var shell = editor.Workspace!;
            AvaloniaTestHost.Pump();

            var rules = (RulesEditorViewModel)shell.Modules.Single(m => m.Id == "rules");
            shell.SelectedModule = rules;
            AvaloniaTestHost.Pump();

            // Each group shows its own settings and the tools that belong to it.
            var view = window.GetVisualDescendants().OfType<RulesModuleView>().Single();
            bool OnScreen<T>()
                where T : Control => view.GetVisualDescendants().OfType<T>().Any(c => c.IsEffectivelyVisible);
            void Show(string name, string filter = "")
            {
                rules.Settings.Selected = rules.Settings.Groups.Single(g => g.Name == name);
                rules.Settings.Filter = filter;
                AvaloniaTestHost.Pump();
                Screenshot(window, filter.Length > 0 ? "rules-filter" : $"rules-{name}");
            }

            rules.Formula.Input = "strenght * 3";
            Show("Levels");
            Assert.Equal(["Levels"], rules.Settings.Page.Select(g => g.Name));
            Assert.True(OnScreen<LevelCurvesView>());
            Assert.False(OnScreen<DamageFormulaView>());
            Assert.False(OnScreen<FormulaTesterView>());

            // The chat channels are set up here, colours included.
            Show("Chat");
            var color = (ColorRuleField)rules.Fields.Single(static field => field.Label == "Global: color");
            var box = view.GetVisualDescendants()
                .OfType<EditorColorField>()
                .Single(static field => field.Label == "Global: color");
            Assert.Equal("#FFC85A", box.Value);
            box.Value = "#112233";
            Assert.Equal("#112233", color.Hex);
            shell.UndoCommand.Execute(null);
            Assert.Equal("#FFC85A", color.Hex);

            Show("Death");
            Assert.False(OnScreen<LevelCurvesView>());
            Assert.False(OnScreen<DamageFormulaView>());
            Assert.False(OnScreen<HitPreviewView>());

            Show("Death", "damage");
            Assert.Contains(rules.Settings.Page, g => g.Name == "Combat");
            Assert.False(OnScreen<DamageFormulaView>());
            Assert.False(OnScreen<FormulaTesterView>());

            Show("Combat");
            Assert.True(OnScreen<DamageFormulaView>());
            Assert.True(OnScreen<FormulaTesterView>());
            Assert.True(OnScreen<HitPreviewView>());
            Assert.False(OnScreen<LevelCurvesView>());
            Assert.Equal("strenght * 3", rules.Formula.Input);

            // Unknown name error reports immediately and does not stage.
            rules.Formula.Input = "strenght * 2";
            Assert.True(rules.Formula.HasError);
            Assert.Contains("strenght", rules.Formula.ErrorMessage, StringComparison.Ordinal);
            rules.Formula.Commit();
            Assert.False(shell.UndoCommand.CanExecute(null));

            // Another edit keeps the text that was never staged.
            var damage = rules.Fields.Single(static field => field.Label == "Base damage");
            damage.Value++;
            Assert.Equal("strenght * 2", rules.Formula.Input);
            shell.UndoCommand.Execute(null);

            // The assistant types in the box by its name.
            var agent = new EditorAgent(window, editor, new EditorAgentDialogs());
            await agent.TypeAsync("base + 1", "Damage formula", commit: false, ct);
            Assert.Equal("base + 1", rules.Formula.Input);

            // Syntax error reports character position and does not stage.
            rules.Formula.Input = "base + (";
            Assert.True(rules.Formula.HasError);
            Assert.Contains("Character", rules.Formula.ErrorMessage, StringComparison.Ordinal);
            rules.Formula.Commit();
            Assert.False(shell.UndoCommand.CanExecute(null));

            // Valid formula updates test box, level curve, stages, and saves.
            var starter = EditorProjects.Open(_game).Snapshot;
            var beforeLast = rules.Tester.CurvePoints.Count > 0 ? rules.Tester.CurvePoints[^1].Value : 0;

            rules.Tester.Level = 5;
            rules.Tester.Strength = 20;
            rules.Tester.PartySize = 3;
            rules.Formula.Input = "base + level * 4 + party.size * 2";
            AvaloniaTestHost.Pump();

            Assert.False(rules.Formula.HasError);
            var expected = starter.Rules.Combat.BaseDamage + 5 * 4 + 3 * 2;
            Assert.Equal(expected.ToString(), rules.Tester.ResultText);
            Assert.Equal(starter.Rules.Progression.MaxLevel, rules.Tester.CurvePoints.Count);
            Assert.Equal(1, rules.Tester.CurvePoints[0].Level);
            Assert.Equal(starter.Rules.Progression.MaxLevel, rules.Tester.CurvePoints[^1].Level);
            Assert.NotEqual(beforeLast, rules.Tester.CurvePoints[^1].Value);

            rules.Formula.Commit();
            AvaloniaTestHost.Pump();
            Assert.True(shell.UndoCommand.CanExecute(null));
            Assert.NotNull(window.CaptureRenderedFrame());

            await shell.Projects.SaveAsync(ct);
            Assert.Equal("Saved.", shell.StatusMessage);

            var reopened = EditorProjects.Open(_game).Snapshot;
            Assert.Equal("base + level * 4 + party.size * 2", reopened.Rules.Combat.DamageFormula);
            window.Close();
        });

    private static void Screenshot(ShellWindow window, string name)
    {
        var frame = window.CaptureRenderedFrame();
        if (Environment.GetEnvironmentVariable("CRYBITS_SCREENSHOTS") is { } folder)
        {
            frame?.Save(Path.Combine(folder, $"{name}.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }
    }

    private static ProjectSession NewSession() => new(EditorTestData.EmptyBase(), new FakeContentStore());
}
