using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Pipeline.Session;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>What the review of the Definitions screen found, and what it fixed.</summary>
public sealed class DefinitionReviewTests
{
    private static Window Show(DefinitionEditorViewModel module)
    {
        var window = new Window
        {
            Content = new DefinitionModuleView { DataContext = module },
            Width = 1440,
            Height = 900,
        };
        window.Show();
        AvaloniaTestHost.Pump();
        return window;
    }

    [Fact]
    public Task ListCells_OfferWhatTheProjectHoldsNow() =>
        AvaloniaTestHost.Run(() =>
        {
            var snapshot = EditorTestData.DefinitionBase();
            using var session = new ProjectSession(snapshot, new FakeContentStore { BaseSnapshot = snapshot });
            var dialogs = new FakeEditorDialogs();
            using var module = new DefinitionEditorViewModel { Dialogs = dialogs };
            module.AttachSession(session);
            module.SelectedKind = ContentType.Of<QuestDefinition>();
            module.StartNew();
            var window = Show(module);
            DefinitionScreen.Press(window, "Add Objectives");
            var quest = module.SelectedDefinition!.Id;

            int Offered()
            {
                module.SelectedKind = ContentType.Of<QuestDefinition>();
                module.SelectedDefinition = module.Definitions.Single(entry => entry.Id == quest);
                AvaloniaTestHost.Pump();
                DefinitionScreen.Press(window, "Objectives row 1 Bring item: choose");
                return dialogs.Offered.Count;
            }

            var before = Offered();
            module.SelectedKind = ContentType.Of<ItemDefinition>();
            module.DuplicateCommand.Execute(null);
            var copy = module.SelectedDefinition!.Id;
            Assert.Equal(before + 1, Offered());

            module.SelectedKind = ContentType.Of<ItemDefinition>();
            module.SelectedDefinition = module.Definitions.Single(entry => entry.Id == copy);
            module.Delete();
            Assert.Equal(before, Offered());
            window.Close();
        });

    [Fact]
    public Task ChoiceFields_NameOnlyTheControlInUse() =>
        AvaloniaTestHost.Run(() =>
        {
            var snapshot = EditorTestData.DefinitionBase();
            using var session = new ProjectSession(snapshot, new FakeContentStore { BaseSnapshot = snapshot });
            using var module = new DefinitionEditorViewModel();
            module.AttachSession(session);
            module.SelectedKind = ContentType.Of<ItemDefinition>();
            var window = Show(module);

            var named = window
                .GetVisualDescendants()
                .OfType<SelectingItemsControl>()
                .Select(static control => AutomationProperties.GetName(control))
                .Where(static name => name is "Kind" or "Equipment slot")
                .ToList();

            Assert.Equal(["Equipment slot", "Kind"], named.Order(StringComparer.Ordinal));
            window.Close();
        });

    [Fact]
    public Task RowActions_StayInSightBesideAWideTable() =>
        AvaloniaTestHost.Run(() =>
        {
            var snapshot = EditorTestData.DefinitionBase();
            using var session = new ProjectSession(snapshot, new FakeContentStore { BaseSnapshot = snapshot });
            using var module = new DefinitionEditorViewModel();
            module.AttachSession(session);
            module.SelectedKind = ContentType.Of<LootTableDefinition>();
            module.StartNew();
            var window = Show(module);
            DefinitionScreen.Press(window, "Add Entries");

            var remove = DefinitionScreen.Named<Button>(window, "Remove Entries row 1");
            var row = DefinitionScreen.Named<Button>(window, "Select Entries row 1");
            var corner = remove.TranslatePoint(new Point(remove.Bounds.Width, remove.Bounds.Height), window)!.Value;

            Assert.True(remove.Bounds.Height > 0);
            Assert.InRange(corner.X, 1, window.Width);
            // The table scrolls sideways; the actions are beside it, level with their row.
            Assert.DoesNotContain(row.FindAncestorOfType<ScrollViewer>(), remove.GetVisualAncestors());
            var top = remove.TranslatePoint(default, window)!.Value.Y;
            Assert.InRange(row.TranslatePoint(default, window)!.Value.Y, top - 16, top + 16);
            window.Close();
        });

    [Fact]
    public Task DialogueText_IsKeptWhenAnotherKindIsChosenAtOnce() =>
        AvaloniaTestHost.Run(() =>
        {
            var snapshot = EditorTestData.DefinitionBase();
            using var session = new ProjectSession(snapshot, new FakeContentStore { BaseSnapshot = snapshot });
            using var module = new DefinitionEditorViewModel();
            module.AttachSession(session);
            module.SelectedKind = ContentType.Of<DialogueDefinition>();
            module.StartNew();
            var id = module.DialogueForm.Id;
            var window = Show(module);

            // Not left, so nothing has staged it yet.
            DefinitionScreen.Named<TextBox>(window, "Node text").Text = "Do not lose me.";
            module.SelectedKind = ContentType.Of<ItemDefinition>();

            Assert.True(session.TryGetDraftSnapshot(out var draft));
            var dialogue = draft!.Definitions.Get<DialogueDefinition>().Get(new ContentId<DialogueDefinition>(id));
            Assert.Equal("Do not lose me.", draft.Localization.Get(dialogue.Nodes[0].Text));
            window.Close();
        });

    [Fact]
    public Task ClassStats_CountTheClassModifiersOfEveryLevel() =>
        AvaloniaTestHost.Run(() =>
        {
            var snapshot = EditorTestData.DefinitionBase();
            var hero = snapshot.Definitions.Classes.Get(EditorTestData.ClassId);
            var changed = snapshot.WithDefinitions(
                snapshot.Definitions with
                {
                    Classes = new DefinitionCatalog<ClassDefinition>([
                        hero with
                        {
                            BaseStats = hero.BaseStats with { Strength = 10 },
                            StatModifiers =
                            [
                                new StatModifier("strength", 3),
                                new StatModifier("strength", 2, PerLevel: true),
                            ],
                        },
                    ]),
                }
            );
            using var session = new ProjectSession(changed, new FakeContentStore { BaseSnapshot = changed });
            using var module = new DefinitionEditorViewModel();
            module.AttachSession(session);
            module.SelectedKind = ContentType.Of<ClassDefinition>();
            var window = Show(module);

            DefinitionScreen.Named<NumericUpDown>(window, "Example level").Value = 3;
            AvaloniaTestHost.Pump();

            var shown = DefinitionScreen
                .Named<ItemsControl>(window, "Class stats")
                .GetVisualDescendants()
                .OfType<TextBlock>()
                .Select(static block => block.Text)
                .ToList();
            // 10, 3 from the class and 2 for each of the two levels above the first.
            Assert.Equal("17", shown[shown.IndexOf("Strength") - 1]);
            window.Close();
        });

    [Fact]
    public Task EveryKind_IsOpenedSavedAndReadBackUnchanged() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var game = StarterGameCopy.CreateWithMiningModule();
            try
            {
                var services = new ServiceCollection();
                services.AddEditors(new EditorShellOptions { RecentProjectsFile = Path.Combine(game, ".recent") });
                services.AddSingleton<IEditorDialogs>(new FakeEditorDialogs());
                using var provider = services.BuildServiceProvider();
                var shell = provider.GetRequiredService<ShellViewModel>();
                var window = provider.GetRequiredService<ShellWindow>();
                window.Show();
                await shell.Projects.OpenProjectAsync(game, ct);
                shell.SelectedModule = shell.Modules.Single(static module => module.Id == "definitions");
                var module = shell.Modules.OfType<DefinitionEditorViewModel>().Single();
                var folder = Path.Combine(game, "definitions");
                var before = Read(folder);

                foreach (var kind in module.Kinds)
                {
                    module.SelectedKind = kind;
                    foreach (var entry in module.Definitions.ToArray())
                    {
                        module.SelectedDefinition = entry;
                        AvaloniaTestHost.Pump();
                    }
                }

                await shell.Projects.SaveAsync(ct);
                Assert.Equal(before, Read(folder));

                // A typed value that was not left is part of the save.
                module.SelectedKind = ContentType.Of<ItemDefinition>();
                AvaloniaTestHost.Pump();
                var id = module.SelectedDefinition!.Id;
                DefinitionScreen.Named<TextBox>(window, "Name").Text = "Saved at once";
                await shell.Projects.SaveAsync(ct);

                var reopened = EditorProjects.Open(game).Snapshot;
                var item = reopened.Definitions.Items.Get(new ContentId<ItemDefinition>(id));
                Assert.Equal("Saved at once", reopened.Localization.Get(item.Name));
                window.Close();
            }
            finally
            {
                Directory.Delete(game, recursive: true);
            }
        });

    private static Dictionary<string, string> Read(string folder) =>
        Directory
            .EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .ToDictionary(static file => file, File.ReadAllText, StringComparer.Ordinal);
}
