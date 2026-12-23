using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Ids;
using CryBits.Editor.Folders;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Services;
using CryBits.Editor.ViewModels;
using CryBits.Editor.Views;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mining.Shared;
using Xunit;

namespace CryBits.Editor.Tests;

/// <summary>
/// Definition types modules add get a generated editor form from the real loaded module type, including
/// the starter game's <c>mygame.ore</c> mining definition.
/// </summary>
public sealed class ModuleDefinitionEditorTests
{
    private static string DisplayText(Avalonia.Controls.TextBlock block) =>
        !string.IsNullOrEmpty(block.Text)
            ? block.Text
            : string.Concat(block.Inlines?.OfType<Avalonia.Controls.Documents.Run>().Select(static run => run.Text) ?? []);

    private static Avalonia.Controls.Control? FindCell(Avalonia.Controls.Control root, string displayName)
    {
        foreach (var label in root.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>()
                     .Where(block => DisplayText(block) == displayName))
        {
            if (label.Parent is not Avalonia.Controls.Grid grid)
            {
                continue;
            }

            var row = Avalonia.Controls.Grid.GetRow(label);
            var cell = grid.Children.OfType<Avalonia.Controls.Control>().FirstOrDefault(child =>
                !ReferenceEquals(child, label) &&
                Avalonia.Controls.Grid.GetRow(child) == row &&
                Avalonia.Controls.Grid.GetColumn(child) == 1);
            if (cell is not null)
            {
                return cell;
            }
        }

        return null;
    }

    private static readonly ContentId<OreDefinition> CopperId =
        new(Guid.Parse("0198f2d4-6c1a-7b3e-9d20-5a1c2e3f4a5b"));

    private static readonly ContentId<OreDefinition> IronId =
        new(Guid.Parse("0198f2d4-6c1a-7b3e-9d20-5a1c2e3f4a5c"));

    [Fact]
    public void Mining_definition_editsThroughAFormGeneratedFromTheRealModuleType()
    {
        var baseSnapshot = EditorTestData.DefinitionBase();
        var ores = baseSnapshot.Definitions.With(
            new DefinitionCatalog<OreDefinition>(
            [
                new OreDefinition
                {
                    Id = CopperId,
                    Name = new LocalizationKey("ore.copper.name"),
                    Experience = 25,
                },
                new OreDefinition
                {
                    Id = IronId,
                    Name = new LocalizationKey("ore.iron.name"),
                    Experience = 250,
                    RequiredLevel = 3,
                },
            ]));
        var snapshot = baseSnapshot.WithDefinitions(ores);
        using var session = new EditorWorkspaceSession(snapshot, new FakeContentStore { BaseSnapshot = snapshot });
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);

        var kind = module.Kinds.Single(candidate => candidate.DefinitionType == typeof(OreDefinition));
        Assert.Equal("mygame.ore", kind.DefinitionName);
        Assert.True(kind.IsModule);
        module.SelectedKind = kind;

        Assert.Equal(2, module.Definitions.Count);
        var copper = module.Definitions.Single(entry => entry.Id == CopperId.Value);
        Assert.Equal("ore.copper.name", copper.Label);
        module.SelectedDefinition = copper;

        DefinitionForm form = Assert.IsType<DefinitionForm>(module.CurrentGeneratedForm);
        Assert.Equal(typeof(OreDefinition), form.DefinitionType);
        Assert.Equal(25, form.GetValue("Experience"));
        Assert.NotNull(form.Adapter!.GetProperties()["Name"]);
        Assert.NotNull(form.Adapter.GetProperties()["Experience"]);
        Assert.NotNull(form.Adapter.GetProperties()["RequiredLevel"]);
        Assert.NotNull(form.Adapter.GetProperties()["Drop"]);

        form.SetValue("Experience", 40);
        form.SetValue("RequiredLevel", 2);
        Assert.True(session.TryGetDraftSnapshot(out var draft));
        var edited = draft!.Definitions.Get<OreDefinition>().Get(CopperId);
        Assert.Equal(40, edited.Experience);
        Assert.Equal(2, edited.RequiredLevel);
        Assert.Equal(250, draft.Definitions.Get<OreDefinition>().Get(IronId).Experience);

        session.Undo();
        Assert.True(session.TryGetDraftSnapshot(out draft));
        var afterOneUndo = draft!.Definitions.Get<OreDefinition>().Get(CopperId);
        Assert.Equal(40, afterOneUndo.Experience);
        Assert.Equal(1, afterOneUndo.RequiredLevel);

        session.Undo();
        Assert.True(session.TryGetDraftSnapshot(out draft));
        Assert.Equal(25, draft!.Definitions.Get<OreDefinition>().Get(CopperId).Experience);

        session.Redo();
        session.Redo();
        Assert.True(session.TryGetDraftSnapshot(out draft));
        Assert.Equal(40, draft!.Definitions.Get<OreDefinition>().Get(CopperId).Experience);
    }

    [Fact]
    public Task Mining_definition_showsItsTabAndEditsFromTheWindow() => AvaloniaTestHost.Run(() =>
    {
        var baseSnapshot = EditorTestData.DefinitionBase();
        var ores = baseSnapshot.Definitions.With(
            new DefinitionCatalog<OreDefinition>(
            [
                new OreDefinition
                {
                    Id = CopperId,
                    Name = new LocalizationKey("ore.copper.name"),
                    Experience = 25,
                },
            ]));
        var snapshot = baseSnapshot.WithDefinitions(ores);
        using var session = new EditorWorkspaceSession(snapshot, new FakeContentStore { BaseSnapshot = snapshot });
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        var view = new DefinitionModuleView { DataContext = module };
        var window = new Avalonia.Controls.Window { Content = view, Width = 1440, Height = 900 };
        window.Show();
        AvaloniaTestHost.Pump();

        var tabs = view.GetVisualDescendants().OfType<Avalonia.Controls.TabControl>()
            .Single(control => Avalonia.Automation.AutomationProperties.GetName(control) == "Definition kinds");
        var headers = tabs.Items.OfType<Avalonia.Controls.TabItem>()
            .Select(static tab => tab.Header?.ToString())
            .ToArray();
        Assert.Contains("mygame.ore", headers);
        tabs.SelectedIndex = Array.IndexOf(headers, "mygame.ore");
        AvaloniaTestHost.Pump();
        Assert.Equal("mygame.ore", module.SelectedKind.DefinitionName);
        Assert.Single(module.Definitions);

        var grid = Assert.IsType<Avalonia.PropertyGrid.Controls.PropertyGrid>(
            view.FindControl<Avalonia.PropertyGrid.Controls.PropertyGrid>("DefinitionPropertyGrid"));
        var label = grid.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>()
            .FirstOrDefault(block => DisplayText(block) == "Experience");
        Assert.NotNull(label);
        Assert.True(label!.IsEffectivelyVisible);
        var experience = FindCell(grid, "Experience") as Avalonia.Controls.NumericUpDown;
        Assert.NotNull(experience);
        experience!.Value = 33;
        experience.RaiseEvent(new Avalonia.Input.FocusChangedEventArgs(Avalonia.Input.InputElement.LostFocusEvent)
        {
            OldFocusedElement = experience,
        });
        AvaloniaTestHost.Pump();

        Assert.True(session.TryGetDraftSnapshot(out var draft));
        Assert.Equal(33, draft!.Definitions.Get<OreDefinition>().Get(CopperId).Experience);

        window.Close();
        AvaloniaTestHost.Pump();
    });

    [Fact]
    public void Editing_a_module_definition_back_to_its_baseline_clears_dirty()
    {
        var baseSnapshot = EditorTestData.DefinitionBase();
        var ores = baseSnapshot.Definitions.With(
            new DefinitionCatalog<OreDefinition>(
            [
                new OreDefinition
                {
                    Id = CopperId,
                    Name = new LocalizationKey("ore.copper.name"),
                    Experience = 25,
                },
            ]));
        var snapshot = baseSnapshot.WithDefinitions(ores);
        using var session = new EditorWorkspaceSession(snapshot, new FakeContentStore { BaseSnapshot = snapshot });
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = module.Kinds.Single(candidate => candidate.DefinitionType == typeof(OreDefinition));
        module.SelectedDefinition = module.Definitions.Single(entry => entry.Id == CopperId.Value);
        var form = Assert.IsType<DefinitionForm>(module.CurrentGeneratedForm);

        form.SetValue("Experience", 40);
        Assert.True(session.HasChanges);
        Assert.Single(session.DirtyDocuments);

        form.SetValue("Experience", 25);
        Assert.False(session.HasChanges);
        Assert.Empty(session.DirtyDocuments);
    }

    [Fact]
    public async Task Mining_definition_opensEditsSavesAndReopensThroughTheProjectFolder()
    {
        var game = StarterGameCopy.CreateWithMiningModule();
        try
        {
            var folder = ProjectFolder.Open(game);
            var ores = folder.Snapshot.Definitions.Get<OreDefinition>();
            Assert.Equal(2, ores.Count);
            Assert.Equal(25, ores.Get(CopperId).Experience);
            Assert.Equal(250, ores.Get(IronId).Experience);

            var store = new ProjectFolderStore(folder);
            using var session = new EditorWorkspaceSession(folder.Snapshot, store, folder.Effects);
            using var module = new DefinitionEditorViewModel();
            module.AttachSession(session);
            module.SelectedKind = module.Kinds.Single(candidate => candidate.DefinitionType == typeof(OreDefinition));
            module.SelectedDefinition = module.Definitions.Single(entry => entry.Id == CopperId.Value);

            var form = Assert.IsType<DefinitionForm>(module.CurrentGeneratedForm);
            form.SetValue("Experience", 42);
            Assert.True(session.TryGetDraftSnapshot(out var draft));
            Assert.Equal(42, draft!.Definitions.Get<OreDefinition>().Get(CopperId).Experience);

            session.Undo();
            Assert.True(session.TryGetDraftSnapshot(out draft));
            Assert.Equal(25, draft!.Definitions.Get<OreDefinition>().Get(CopperId).Experience);
            Assert.False(session.HasChanges);
            Assert.Empty(session.DirtyDocuments);
            session.Redo();

            var result = await session.SaveAsync(TestContext.Current.CancellationToken);
            Assert.Equal(EditorSaveOutcome.Saved, result.Outcome);

            var copperPath = Path.Combine(game, "definitions", "mygame.ore", "copper.json");
            var ironPath = Path.Combine(game, "definitions", "mygame.ore", "iron.json");
            Assert.Contains("\"experience\": 42", File.ReadAllText(copperPath), StringComparison.Ordinal);
            Assert.Contains("\"experience\": 250", File.ReadAllText(ironPath), StringComparison.Ordinal);

            var reopened = ProjectFolder.Open(game).Snapshot.Definitions;
            Assert.Equal(42, reopened.Get<OreDefinition>().Get(CopperId).Experience);
            Assert.Equal(250, reopened.Get<OreDefinition>().Get(IronId).Experience);
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }
}
