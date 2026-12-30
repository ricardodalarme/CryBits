using System.Globalization;
using Avalonia.Headless;
using CryBits.Content.Formulas;
using CryBits.Editor.Panels.Rules;
using CryBits.Editor.Panels.Shell;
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
        var rules = new RulesEditorViewModel { DamageFormulaInput = "base + str" };

        Assert.Contains(rules.SuggestedCompletions, c => c.Name == "strength");

        var strength = rules.SuggestedCompletions.First(c => c.Name == "strength");
        rules.InsertCompletion(strength);

        Assert.Equal("base + strength", rules.DamageFormulaInput);
        Assert.False(rules.HasFormulaError);
    }

    /// <summary>The test box reads the target's own numbers, and answers every name the check accepts.</summary>
    [Fact]
    public void Test_values_read_the_target_and_answer_every_name()
    {
        var rules = new RulesEditorViewModel
        {
            TestLevel = 7,
            TestTargetLevel = 3,
            TestTargetAgility = 21,
            DamageFormulaInput = "target.level * 100 + target.agility",
        };
        Assert.Equal("321", rules.TestResultText);

        rules.DamageFormulaInput = "endurance";
        Assert.Equal("10", rules.TestResultText);

        var names = FormulaCompletions
            .BuiltIn.Where(completion => completion.Kind == FormulaCompletionKind.Variable)
            .Select(completion => completion.Name)
            .SelectMany(name =>
                name.Contains('.', StringComparison.Ordinal) ? [name] : new[] { name, $"target.{name}" }
            );
        foreach (var name in names)
        {
            rules.DamageFormulaInput = $"1000000 + {name}";
            Assert.False(rules.HasFormulaError, name);
            Assert.True(long.Parse(rules.TestResultText, CultureInfo.InvariantCulture) >= 1000000, name);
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
            var shell = provider.GetRequiredService<ShellViewModel>();
            var window = provider.GetRequiredService<ShellWindow>();
            window.Show();

            await shell.Projects.OpenProjectAsync(_game, ct);
            AvaloniaTestHost.Pump();

            var rules = (RulesEditorViewModel)shell.Modules.Single(m => m.Id == "rules");
            shell.SelectedModule = rules;
            AvaloniaTestHost.Pump();

            // Unknown name error reports immediately and does not stage.
            rules.DamageFormulaInput = "strenght * 2";
            Assert.True(rules.HasFormulaError);
            Assert.Contains("strenght", rules.FormulaErrorMessage, StringComparison.Ordinal);
            rules.CommitDamageFormula();
            Assert.False(shell.UndoCommand.CanExecute(null));

            // Syntax error reports character position and does not stage.
            rules.DamageFormulaInput = "base + (";
            Assert.True(rules.HasFormulaError);
            Assert.Contains("Character", rules.FormulaErrorMessage, StringComparison.Ordinal);
            rules.CommitDamageFormula();
            Assert.False(shell.UndoCommand.CanExecute(null));

            // Valid formula updates test box, level curve, stages, and saves.
            var starter = EditorProjects.Open(_game).Snapshot;
            var beforeLast = rules.CurvePoints.Count > 0 ? rules.CurvePoints[^1].Value : 0;

            rules.TestLevel = 5;
            rules.TestStrength = 20;
            rules.TestPartySize = 3;
            rules.DamageFormulaInput = "base + level * 4 + party.size * 2";
            AvaloniaTestHost.Pump();

            Assert.False(rules.HasFormulaError);
            var expected = starter.Rules.Combat.BaseDamage + 5 * 4 + 3 * 2;
            Assert.Equal(expected.ToString(), rules.TestResultText);
            Assert.Equal(starter.Rules.Progression.MaxLevel, rules.CurvePoints.Count);
            Assert.Equal(1, rules.CurvePoints[0].Level);
            Assert.Equal(starter.Rules.Progression.MaxLevel, rules.CurvePoints[^1].Level);
            Assert.NotEqual(beforeLast, rules.CurvePoints[^1].Value);

            rules.CommitDamageFormula();
            AvaloniaTestHost.Pump();
            Assert.True(shell.UndoCommand.CanExecute(null));
            Assert.NotNull(window.CaptureRenderedFrame());

            await shell.Projects.SaveAsync(ct);
            Assert.Equal("Saved.", shell.StatusMessage);

            var reopened = EditorProjects.Open(_game).Snapshot;
            Assert.Equal("base + level * 4 + party.size * 2", reopened.Rules.Combat.DamageFormula);
            window.Close();
        });
}
