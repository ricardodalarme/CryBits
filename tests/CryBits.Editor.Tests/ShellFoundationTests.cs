using Avalonia.Controls;
using Avalonia.VisualTree;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Panels.Rules;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Ui.Layout;
using CryBits.Editor.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>What the shell owes every module: questions before loss, checking and a way to the source.</summary>
public sealed class ShellFoundationTests
{
    [Fact]
    public Task Reverting_asks_first_and_no_keeps_the_changes() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var dialogs = new FakeEditorDialogs { ConfirmResult = false };
            using var provider = EditorComposition.Build(EditorTestData.Options(), dialogs);
            var shell = provider.GetRequiredService<ShellViewModel>();
            var folder = StarterGameCopy.Create();
            try
            {
                await shell.Projects.OpenProjectAsync(folder, TestContext.Current.CancellationToken);
                shell.ApplyEdit(EditorTestData.LocalizationEdit());

                await shell.RevertCommand.ExecuteAsync();

                Assert.True(shell.Checking.IsDirty);
                Assert.Equal("Revert to last save?", Assert.Single(dialogs.Confirmations).Title);
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        });

    [Fact]
    public Task A_rules_edit_is_reported_and_a_map_is_reached_by_its_document() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = EditorComposition.Build(EditorTestData.Options(), new FakeEditorDialogs());
            var shell = provider.GetRequiredService<ShellViewModel>();
            var folder = StarterGameCopy.Create();
            try
            {
                await shell.Projects.OpenProjectAsync(folder, TestContext.Current.CancellationToken);
                var rules = shell.Modules.OfType<RulesEditorViewModel>().Single();
                var staged = 0;
                rules.EditStaged += (_, _) => staged++;
                rules.DamageFormulaInput = "base + 1";
                rules.CommitDamageFormula();
                Assert.Equal(1, staged);

                var maps = shell.Modules.OfType<MapEditorViewModel>().Single();
                var second = maps.Explorer.FilteredMaps[1];
                var path = DocumentPath.Map(new MapId(second.Id.Value));
                Assert.True(maps.Handles(path));
                maps.Reveal(path);
                Assert.Equal(second.Id, maps.Explorer.SelectedEntry!.Id);
                Assert.Equal(second.Name, maps.NameOf(path));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        });

    [Fact]
    public Task Deleting_a_map_names_what_leads_to_it() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var dialogs = new FakeEditorDialogs { ConfirmResult = false };
            using var provider = EditorComposition.Build(EditorTestData.Options(), dialogs);
            var shell = provider.GetRequiredService<ShellViewModel>();
            var folder = StarterGameCopy.Create();
            try
            {
                await shell.Projects.OpenProjectAsync(folder, TestContext.Current.CancellationToken);
                var maps = shell.Modules.OfType<MapEditorViewModel>().Single();
                maps.Explorer.SelectedEntry = maps.Explorer.FilteredMaps.Single(map => map.Name == "Village house");

                await maps.Explorer.DeleteMapCommand.ExecuteAsync();

                Assert.DoesNotContain("Nothing uses it", Assert.Single(dialogs.Confirmations).Message);
                Assert.Contains(maps.Explorer.FilteredMaps, map => map.Name == "Village house");
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        });

    [Fact]
    public void A_picker_lists_the_definitions_of_a_kind_by_name()
    {
        var folder = StarterGameCopy.Create();
        try
        {
            var content = EditorProjects.Open(folder).Snapshot;

            var items = DefinitionNames.PickerItems(content, ContentType.Of<ItemDefinition>());

            Assert.Contains(items, item => item.Name == "Health potion");
            Assert.Equal(
                items.Select(item => item.Name).Order(StringComparer.CurrentCultureIgnoreCase),
                items.Select(item => item.Name)
            );
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public Task A_module_layout_gives_an_empty_side_no_room() =>
        AvaloniaTestHost.Run(() =>
        {
            var center = new Border();
            var window = new Window
            {
                Width = 800,
                Height = 400,
                Content = new ModuleLayout { Left = new Border(), Center = center },
            };
            window.Show();
            AvaloniaTestHost.Pump();

            var grid = window.GetVisualDescendants().OfType<Grid>().First();
            Assert.Equal(240, grid.ColumnDefinitions[0].ActualWidth);
            Assert.Equal(0, grid.ColumnDefinitions[4].ActualWidth);
            Assert.True(center.Bounds.Width > 500);

            var layout = (ModuleLayout)window.Content!;
            layout.Right = new Border();
            layout.LeftWidth = 200;
            AvaloniaTestHost.Pump();
            Assert.Equal(200, grid.ColumnDefinitions[0].ActualWidth);
            Assert.Equal(265, grid.ColumnDefinitions[4].ActualWidth);
            window.Close();
        });
}
