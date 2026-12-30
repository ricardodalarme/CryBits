using Avalonia.Headless;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Rules;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>Verifies creating, editing, saving, and reusing named variables in the editor.</summary>
public sealed class VariablesScreenTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    /// <summary>A maker can create a world variable on the Variables tab, save, reopen, and see it in formula completions.</summary>
    [Fact]
    public Task Variables_tab_creates_edits_saves_and_feeds_formula_completions() =>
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

            var defs = (DefinitionEditorViewModel)shell.Modules.Single(m => m.Id == "definitions");
            shell.SelectedModule = defs;
            defs.SelectedKind = ContentType.Of<VariableDefinition>();
            AvaloniaTestHost.Pump();

            defs.StartNew();
            AvaloniaTestHost.Pump();

            defs.Form<VariableDefinition>().SetValue("Name", "Guild banner");
            defs.Form<VariableDefinition>().SetValue("Key", "guild_banner");
            defs.Form<VariableDefinition>().SetValue("Kind", VariableType.Number);
            defs.Form<VariableDefinition>().SetValue("Scope", VariableScope.World);
            defs.Form<VariableDefinition>().SetValue("DefaultNumber", 0);
            defs.Save();
            AvaloniaTestHost.Pump();

            Assert.NotNull(window.CaptureRenderedFrame());

            await shell.Projects.SaveAsync(ct);
            Assert.Equal("Saved.", shell.StatusMessage);

            var reopened = EditorProjects.Open(_game).Snapshot;
            var variable = Assert.Single(reopened.Definitions.Variables.Items, v => v.Key == "guild_banner");
            Assert.Equal(VariableScope.World, variable.Scope);
            Assert.Equal(VariableType.Number, variable.Kind);

            var rules = (RulesEditorViewModel)shell.Modules.Single(m => m.Id == "rules");
            rules.Formula.Input = "world.guild";
            Assert.Contains(rules.Formula.Completions, c => c.Name == "world.guild_banner");

            window.Close();
        });
}
