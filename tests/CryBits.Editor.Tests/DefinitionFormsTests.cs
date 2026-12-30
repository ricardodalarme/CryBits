using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Pipeline.Session;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Workspace;
using Microsoft.Extensions.DependencyInjection;
using Nox.Avalonia;

namespace CryBits.Editor.Tests;

/// <summary>
/// Headless verification of the generated definition forms, the dialogue and quest editors, and the
/// converted class/item/NPC/shop forms through save and reopen.
/// </summary>
public sealed class DefinitionFormsTests
{
    [Fact]
    public Task GeneratedForm_EditsThroughTheFormWithUndoKeyboardAndValidation() =>
        AvaloniaTestHost.RunAsync(() =>
        {
            var baseSnapshot = EditorTestData.DefinitionBase();
            using var session = new ProjectSession(baseSnapshot, new FakeContentStore { BaseSnapshot = baseSnapshot });
            using var module = new DefinitionEditorViewModel(assetName: id =>
                id == EditorTestData.IconId ? "icon.png" : "tiles.png"
            );
            var dialogs = new FakeEditorDialogs();
            module.Dialogs = dialogs;
            module.AttachSession(session);
            module.SelectedKind = ContentType.Of<ItemDefinition>();
            var view = new DefinitionModuleView { DataContext = module };
            var window = new Window
            {
                Content = view,
                Width = 1440,
                Height = 900,
            };
            window.Show();
            AvaloniaTestHost.Pump();

            DefinitionScreen.Named<TextBox>(view, "Name");
            DefinitionScreen.Named<Button>(view, "Icon: choose");
            DefinitionScreen.Named<NumericUpDown>(view, "Price");
            DefinitionScreen.Named<StackPanel>(view, "Attribute bonuses");

            DefinitionScreen.Type(view, "Name", "Super Potion");
            Assert.True(session.TryGetDraftSnapshot(out var draft));
            var savedItem = draft!.Definitions.Items.Get(EditorTestData.ItemId);
            Assert.Equal("Super Potion", draft.Localization.Get(savedItem.Name));

            session.Undo();
            AvaloniaTestHost.Pump();
            Assert.Equal("Potion", DefinitionScreen.Named<TextBox>(view, "Name").Text);

            // Enter commits a typed value, so the form works with the keyboard.
            var typed = DefinitionScreen.Named<TextBox>(view, "Name");
            typed.Text = "Typed Potion";
            typed.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            AvaloniaTestHost.Pump();
            Assert.True(session.TryGetDraftSnapshot(out draft));
            Assert.Equal(
                "Typed Potion",
                draft!.Localization.Get(draft.Definitions.Items.Get(EditorTestData.ItemId).Name)
            );
            session.Undo();
            AvaloniaTestHost.Pump();

            var price = DefinitionScreen.Named<NumericUpDown>(view, "Price");
            price.Value = 12;
            DefinitionScreen.Leave(price);
            Assert.True(session.TryGetDraftSnapshot(out draft));
            Assert.Equal(12, draft!.Definitions.Items.Get(EditorTestData.ItemId).Price);
            session.Undo();
            AvaloniaTestHost.Pump();
            Assert.Equal(5, DefinitionScreen.Named<NumericUpDown>(view, "Price").Value);

            // A value below the field's minimum does not change the record.
            var stack = DefinitionScreen.Named<NumericUpDown>(view, "Max stack");
            stack.Value = 0;
            DefinitionScreen.Leave(stack);
            Assert.True(session.TryGetDraftSnapshot(out draft));
            Assert.Equal(10, draft!.Definitions.Items.Get(EditorTestData.ItemId).MaxStack);
            Assert.NotNull(stack.FindAncestorOfType<FormRow>()!.Error);

            // A reference row opens the searchable picker.
            dialogs.Pick = EditorTestData.TextureId.Value.ToString("D");
            DefinitionScreen.Press(view, "Icon: choose");
            Assert.True(session.TryGetDraftSnapshot(out draft));
            Assert.Equal(EditorTestData.TextureId, draft!.Definitions.Items.Get(EditorTestData.ItemId).Icon);

            // A list field adds a row and edits its cells.
            DefinitionScreen.Press(view, "Add Attribute bonuses");
            Assert.True(session.TryGetDraftSnapshot(out draft));
            Assert.Equal(2, draft!.Definitions.Items.Get(EditorTestData.ItemId).Modifiers.Length);

            var bonus = DefinitionScreen.Named<NumericUpDown>(view, "Attribute bonuses row 2 Bonus");
            bonus.Value = 3;
            DefinitionScreen.Leave(bonus);
            Assert.True(session.TryGetDraftSnapshot(out draft));
            Assert.Equal(3, draft!.Definitions.Items.Get(EditorTestData.ItemId).Modifiers[1].Amount);

            window.Close();
            AvaloniaTestHost.Pump();
            return Task.CompletedTask;
        });

    [Fact]
    public Task DialogueAndQuestEditors_ShowControlsAndCommitChanges() =>
        AvaloniaTestHost.RunAsync(() =>
        {
            var baseSnapshot = EditorTestData.DefinitionBase();
            using var session = new ProjectSession(baseSnapshot, new FakeContentStore { BaseSnapshot = baseSnapshot });
            using var module = new DefinitionEditorViewModel();
            var dialogs = new FakeEditorDialogs();
            module.Dialogs = dialogs;
            module.AttachSession(session);
            module.SelectedKind = ContentType.Of<DialogueDefinition>();
            module.StartNew();
            var dialogueId = module.DialogueForm.Id;
            var view = new DefinitionModuleView { DataContext = module };
            var window = new Window
            {
                Content = view,
                Width = 1440,
                Height = 900,
            };
            window.Show();
            AvaloniaTestHost.Pump();

            var nodeText = view.GetVisualDescendants()
                .OfType<TextBox>()
                .Single(box => AutomationProperties.GetName(box) == "Node text");
            nodeText.Text = "Hello from the window.";
            nodeText.RaiseEvent(
                new FocusChangedEventArgs(InputElement.LostFocusEvent) { OldFocusedElement = nodeText }
            );
            AvaloniaTestHost.Pump();
            Assert.True(session.TryGetDraftSnapshot(out var draft));
            var dialogue = draft!
                .Definitions.Get<DialogueDefinition>()
                .Get(new ContentId<DialogueDefinition>(dialogueId));
            Assert.Equal("Hello from the window.", draft.Localization.Get(dialogue.Nodes[0].Text));

            var addNode = view.GetVisualDescendants()
                .OfType<Button>()
                .Single(button => AutomationProperties.GetName(button) == "Add dialogue node");
            Assert.Same(module.DialogueForm.AddNodeCommand, addNode.Command);
            addNode.Command!.Execute(null);
            AvaloniaTestHost.Pump();
            Assert.True(session.TryGetDraftSnapshot(out draft));
            Assert.Equal(
                2,
                draft!
                    .Definitions.Get<DialogueDefinition>()
                    .Get(new ContentId<DialogueDefinition>(dialogueId))
                    .Nodes.Length
            );

            var addChoice = view.GetVisualDescendants()
                .OfType<Button>()
                .First(button => AutomationProperties.GetName(button) == "Add dialogue choice");
            Assert.NotNull(addChoice.Command);
            addChoice.Command!.Execute(null);
            AvaloniaTestHost.Pump();
            var choiceText = view.GetVisualDescendants()
                .OfType<TextBox>()
                .Single(box => AutomationProperties.GetName(box) == "Choice text");
            choiceText.Text = "Follow me.";
            choiceText.RaiseEvent(
                new FocusChangedEventArgs(InputElement.LostFocusEvent) { OldFocusedElement = choiceText }
            );
            AvaloniaTestHost.Pump();
            Assert.True(session.TryGetDraftSnapshot(out draft));
            dialogue = draft!.Definitions.Get<DialogueDefinition>().Get(new ContentId<DialogueDefinition>(dialogueId));
            Assert.Equal("Follow me.", draft.Localization.Get(dialogue.Nodes[0].Choices[0].Text));

            // Switch to quests: the property grid shows the generated quest fields.
            module.SelectedKind = ContentType.Of<QuestDefinition>();
            module.StartNew();
            var questId = module.Form<QuestDefinition>().Id;
            AvaloniaTestHost.Pump();
            DefinitionScreen.Named<TextBox>(view, "Description");
            DefinitionScreen.Named<StackPanel>(view, "Objectives");
            DefinitionScreen.Named<StackPanel>(view, "Rewards");
            DefinitionScreen.Named<NumericUpDown>(view, "Experience");

            DefinitionScreen.Type(view, "Name", "Lost Ring");
            Assert.True(session.TryGetDraftSnapshot(out draft));
            var quest = draft!.Definitions.Get<QuestDefinition>().Get(new ContentId<QuestDefinition>(questId));
            Assert.Equal("Lost Ring", draft.Localization.Get(quest.Name));

            DefinitionScreen.Press(view, "Add Objectives");
            Assert.True(session.TryGetDraftSnapshot(out draft));
            Assert.Single(
                draft!.Definitions.Get<QuestDefinition>().Get(new ContentId<QuestDefinition>(questId)).Objectives
            );

            dialogs.Pick = EditorTestData.ItemId.Value.ToString("D");
            DefinitionScreen.Press(view, "Objectives row 1 Bring item: choose");
            Assert.True(session.TryGetDraftSnapshot(out draft));
            quest = draft!.Definitions.Get<QuestDefinition>().Get(new ContentId<QuestDefinition>(questId));
            Assert.Equal(EditorTestData.ItemId, quest.Objectives[0].Item);

            window.Close();
            AvaloniaTestHost.Pump();
            return Task.CompletedTask;
        });

    [Fact]
    public Task ConvertedForms_EditUndoSaveAndReopenThroughTheShell() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var game = StarterGameCopy.Create();
            try
            {
                var dialogs = new FakeEditorDialogs();
                var services = new ServiceCollection();
                services.AddEditors(
                    new EditorShellOptions
                    {
                        ValidationDebounce = TimeSpan.Zero,
                        RecentProjectsFile = Path.Combine(game, ".recent"),
                    }
                );
                services.AddSingleton<IEditorDialogs>(dialogs);
                using var provider = services.BuildServiceProvider();
                var shell = provider.GetRequiredService<ShellViewModel>();
                var window = provider.GetRequiredService<ShellWindow>();
                window.Show();
                await shell.Projects.OpenProjectAsync(game, ct);
                AvaloniaTestHost.Pump();
                Assert.Empty(dialogs.Errors);

                var module = Assert.IsType<DefinitionEditorViewModel>(
                    shell.Modules.Single(static candidate => candidate.Id == "definitions")
                );

                module.SelectedKind = ContentType.Of<ClassDefinition>();
                var classEntry = module.Definitions[0];
                module.SelectedDefinition = classEntry;
                var classStrength = (int)module.Form<ClassDefinition>().GetValue("BaseStats.Strength")!;
                module.Form<ClassDefinition>().SetValue("BaseStats.Strength", classStrength + 2);
                Assert.Equal(classStrength + 2, module.Form<ClassDefinition>().GetValue("BaseStats.Strength"));
                shell.Undo();
                AvaloniaTestHost.Pump();
                Assert.Equal(classStrength, module.Form<ClassDefinition>().GetValue("BaseStats.Strength"));
                shell.Redo();
                AvaloniaTestHost.Pump();
                Assert.Equal(classStrength + 2, module.Form<ClassDefinition>().GetValue("BaseStats.Strength"));

                module.SelectedKind = ContentType.Of<ItemDefinition>();
                var itemEntry = module.Definitions[0];
                module.SelectedDefinition = itemEntry;
                var price = (int)module.Form<ItemDefinition>().GetValue("Price")!;
                module.Form<ItemDefinition>().SetValue("Price", price + 3);
                shell.Undo();
                shell.Redo();
                Assert.Equal(price + 3, module.Form<ItemDefinition>().GetValue("Price"));

                module.SelectedKind = ContentType.Of<NpcDefinition>();
                var npcEntry = module.Definitions[0];
                module.SelectedDefinition = npcEntry;
                var speed = (int)module.Form<NpcDefinition>().GetValue("MovementSpeed")!;
                module.Form<NpcDefinition>().SetValue("MovementSpeed", speed + 1);
                shell.Undo();
                shell.Redo();
                Assert.Equal(speed + 1, module.Form<NpcDefinition>().GetValue("MovementSpeed"));

                module.SelectedKind = ContentType.Of<ShopDefinition>();
                var shopEntry = module.Definitions[0];
                module.SelectedDefinition = shopEntry;
                var stock = Assert.IsType<PropertyGridListValue>(module.Form<ShopDefinition>().GetValue("Items"));
                var rows = stock.Rows.Select(static row => new PropertyGridListRow([.. row.Values])).ToArray();
                var buyPrice = (int)rows[0].Values[1]!;
                rows[0].Values[1] = buyPrice + 4;
                module.Form<ShopDefinition>().SetValue("Items", new PropertyGridListValue(rows));
                shell.Undo();
                AvaloniaTestHost.Pump();
                Assert.Equal(
                    buyPrice,
                    Assert
                        .IsType<PropertyGridListValue>(module.Form<ShopDefinition>().GetValue("Items"))
                        .Rows[0]
                        .Values[1]
                );
                shell.Redo();
                AvaloniaTestHost.Pump();
                Assert.Equal(
                    buyPrice + 4,
                    Assert
                        .IsType<PropertyGridListValue>(module.Form<ShopDefinition>().GetValue("Items"))
                        .Rows[0]
                        .Values[1]
                );

                await shell.Projects.SaveAsync(ct);
                Assert.Equal("Saved.", shell.StatusMessage);

                var reopened = EditorProjects.Open(game).Snapshot;
                Assert.Equal(
                    classStrength + 2,
                    reopened.Definitions.Classes.Get(new ContentId<ClassDefinition>(classEntry.Id)).BaseStats.Strength
                );
                Assert.Equal(
                    price + 3,
                    reopened.Definitions.Items.Get(new ContentId<ItemDefinition>(itemEntry.Id)).Price
                );
                Assert.Equal(
                    speed + 1,
                    reopened.Definitions.Npcs.Get(new ContentId<NpcDefinition>(npcEntry.Id)).MovementSpeed
                );
                Assert.Equal(
                    buyPrice + 4,
                    reopened.Definitions.Shops.Get(new ContentId<ShopDefinition>(shopEntry.Id)).Items[0].BuyPrice
                );

                window.Close();
                AvaloniaTestHost.Pump();
            }
            finally
            {
                Directory.Delete(game, recursive: true);
            }
        });
}
