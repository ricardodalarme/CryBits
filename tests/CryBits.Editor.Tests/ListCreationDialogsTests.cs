using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using CryBits.Editor.Panels.Animations;
using CryBits.Editor.Panels.Localization;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Panels.Tilesets;
using CryBits.Editor.Ui.Dialogs;
using Microsoft.Extensions.DependencyInjection;
using Nox.Avalonia;

namespace CryBits.Editor.Tests;

/// <summary>List add actions collect their values in the editor's modal dialogs.</summary>
public sealed class ListCreationDialogsTests
{
    [Fact]
    public Task List_add_actions_open_dialogs_instead_of_inline_forms() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var game = StarterGameCopy.Create();
            try
            {
                using var provider = EditorComposition.Build(EditorTestData.Options());
                var editor = provider.GetRequiredService<EditorViewModel>();
                var window = provider.GetRequiredService<ShellWindow>();
                var dialogs = Assert.IsType<AvaloniaEditorDialogs>(editor.DialogHost);
                window.Width = 1440;
                window.Height = 900;
                window.Show();
                await editor.OpenProjectAsync(game, TestContext.Current.CancellationToken);
                var shell = editor.Workspace!;

                var tilesets = shell.Modules.OfType<TilesetEditorViewModel>().Single();
                shell.SelectedModule = tilesets;
                AvaloniaTestHost.Pump();
                AssertNoTextBox(window, "New tileset name");
                var createTileset = tilesets.Creator.NewTilesetCommand.ExecuteAsync();
                AvaloniaTestHost.Pump();
                var tilesetDialog = Assert.IsType<NewTilesetDialog>(dialogs.Current);
                tilesetDialog.Name = "Dialog tileset";
                Assert.True(tilesetDialog.CanAccept);
                AvaloniaTestHost.Screenshot(window, "list-add-tileset");
                tilesetDialog.Choose(DialogResult.Primary);
                await createTileset;
                Assert.Contains(tilesets.Tilesets, entry => entry.Label == "Dialog tileset");

                var localization = shell.Modules.OfType<LocalizationEditorViewModel>().Single();
                shell.SelectedModule = localization;
                AvaloniaTestHost.Pump();
                AssertNoTextBox(window, "New locale code");
                var addLocale = localization.Locales.AddCommand.ExecuteAsync();
                AvaloniaTestHost.Pump();
                var localeDialog = Assert.IsType<TextPromptDialog>(dialogs.Current);
                Assert.False(localeDialog.HasError);
                Assert.False(localeDialog.CanAccept);
                localeDialog.Value = "bad code";
                Assert.True(localeDialog.HasError);
                Assert.False(localeDialog.CanAccept);
                localeDialog.Value = "fr";
                Assert.False(localeDialog.HasError);
                Assert.True(localeDialog.CanAccept);
                AvaloniaTestHost.Screenshot(window, "list-add-language");
                localeDialog.Choose(DialogResult.Primary);
                await addLocale;
                Assert.Contains("fr", localization.Locales.Codes);

                AssertNoTextBox(window, "Key name");
                var addKey = localization.AddEntryCommand.ExecuteAsync();
                AvaloniaTestHost.Pump();
                var keyDialog = Assert.IsType<AddLocalizationEntryDialog>(dialogs.Current);
                Assert.False(keyDialog.HasError);
                Assert.False(keyDialog.CanAccept);
                keyDialog.Key = "bad key";
                Assert.True(keyDialog.HasError);
                Assert.False(keyDialog.CanAccept);
                keyDialog.Key = "dialog.new-key";
                keyDialog.Value = "Added from a dialog";
                Assert.False(keyDialog.HasError);
                Assert.True(keyDialog.CanAccept);
                AvaloniaTestHost.Screenshot(window, "list-add-key");
                keyDialog.Choose(DialogResult.Primary);
                await addKey;
                Assert.Contains(localization.Entries, entry => entry.KeyText == "dialog.new-key");

                var animations = shell.Modules.OfType<AnimationsViewModel>().Single();
                shell.SelectedModule = animations;
                animations.Cutter.SelectedSheet = animations.Cutter.Sheets.Single(sheet => sheet.Name == "knight.png");
                AvaloniaTestHost.Pump();
                AssertNoTextBox(window, "Animation name");
                var addAnimation = animations.ClipList.AddClipCommand.ExecuteAsync();
                AvaloniaTestHost.Pump();
                var animationDialog = Assert.IsType<TextPromptDialog>(dialogs.Current);
                Assert.False(animationDialog.HasError);
                Assert.False(animationDialog.CanAccept);
                animationDialog.Value = "bad name";
                Assert.True(animationDialog.HasError);
                Assert.False(animationDialog.CanAccept);
                animationDialog.Value = "sit";
                Assert.False(animationDialog.HasError);
                Assert.True(animationDialog.CanAccept);
                AvaloniaTestHost.Screenshot(window, "list-add-animation");
                animationDialog.Choose(DialogResult.Primary);
                await addAnimation;
                Assert.Contains("sit", animations.ClipList.Clips);

                var renameAnimation = animations.ClipList.RenameClipCommand.ExecuteAsync();
                AvaloniaTestHost.Pump();
                var renameDialog = Assert.IsType<TextPromptDialog>(dialogs.Current);
                Assert.False(renameDialog.HasError);
                Assert.True(renameDialog.CanAccept);
                renameDialog.Value = "rest";
                AvaloniaTestHost.Screenshot(window, "list-rename-animation");
                renameDialog.Choose(DialogResult.Primary);
                await renameAnimation;
                Assert.Contains("rest", animations.ClipList.Clips);

                window.Close();
                AvaloniaTestHost.Pump();
            }
            finally
            {
                Directory.Delete(game, recursive: true);
            }
        });

    private static void AssertNoTextBox(Window window, string name) =>
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBox>(), box =>
            AutomationProperties.GetName(box) == name
        );
}
