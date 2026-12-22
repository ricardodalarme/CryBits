using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Workspace.Diffs;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Services;
using Xunit;

namespace CryBits.Editor.Tests;

/// <summary>
/// The definition editors: typed form mapping, reference pickers, typed edits, undo/redo, and the
/// publish replay.
/// </summary>
public sealed class DefinitionEditorTests
{
    [Fact]
    public void ItemForm_MapsTheTypedDefinitionIntoTheFormAndBack()
    {
        using var session = CreateSession(out var gateway);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = DefinitionEditorKind.Item;

        ItemDefinitionFormViewModel form = module.ItemForm;
        Assert.Equal(EditorTestData.ItemId, form.Id);
        Assert.False(form.IsNew);
        Assert.Equal("Potion", form.Name);
        Assert.Equal(ItemKind.Consumable, form.Kind);
        Assert.True(form.Stackable);
        Assert.Equal(10, form.MaxStack);
        Assert.Equal(5, form.Price);
        Assert.Equal(EditorTestData.IconId, form.Icon.SelectedId);
        Assert.Single(form.RequiredClass.Options);
        Assert.Single(form.Modifiers.Rows);
        Assert.Single(form.PotionEffects.Rows);

        form.RequiredClass.Select(EditorTestData.ClassId);
        Assert.True(form.TryBuild(out ItemDefinition? built, out var issues));
        Assert.Empty(issues);
        Assert.NotNull(built);
        Assert.Equal(EditorTestData.ItemId, built!.Id);
        Assert.Equal(EditorTestData.ClassId, built.RequiredClass);
        Assert.Equal(EditorTestData.IconId, built.Icon);
        Assert.Single(built.Modifiers);
        Assert.Single(built.PotionEffects);
        Assert.False(session.HasChanges);
        Assert.Empty(gateway.Saved);
    }

    [Fact]
    public void NpcForm_UsesTheSpriteAndShopPickers()
    {
        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = DefinitionEditorKind.Npc;

        NpcDefinitionFormViewModel form = module.NpcForm;
        Assert.Equal(EditorTestData.NpcId, form.Id);
        Assert.Equal(EditorTestData.IconId, form.Sprite.SelectedId);
        Assert.Single(form.Shop.Options);
        Assert.Equal(EditorTestData.ShopId, form.Shop.SelectedId);
        Assert.Equal("Squeak", form.Dialogue);
        Assert.Equal(1, form.DropCount);
        Assert.Contains(NpcBehavior.Idle, form.Behaviors);

        Assert.True(form.TryBuild(out NpcDefinition? built, out var issues));
        Assert.Empty(issues);
        Assert.Equal(EditorTestData.ShopId, built!.Shop);
        Assert.Single(built.Drops);
    }

    [Fact]
    public void NpcForm_PreservesTheConversationReference()
    {
        var baseSnapshot = EditorTestData.DefinitionBase();
        var dialogueId = new ContentId<DialogueDefinition>(
            Guid.Parse("44444444-0000-4000-8000-000000000044"));
        var dialogue = new DialogueDefinition
        {
            Id = dialogueId,
            Name = LocalizationKey.Empty,
            Nodes =
            [
                new DialogueNode
                {
                    Key = "start",
                    Text = new LocalizationKey("npc.test.dialogue"),
                },
            ],
        };
        var npcs = baseSnapshot.Definitions.Npcs.Items
            .Select(candidate => candidate.Id == EditorTestData.NpcId
                ? candidate with { Conversation = dialogueId }
                : candidate)
            .ToArray();
        var definitions = new DefinitionSet(
            baseSnapshot.Definitions.Classes,
            baseSnapshot.Definitions.Items,
            new DefinitionCatalog<NpcDefinition>(npcs),
            baseSnapshot.Definitions.Shops,
            baseSnapshot.Definitions.Tilesets)
            .With(new DefinitionCatalog<DialogueDefinition>([dialogue]));
        var snapshot = new ContentSnapshot(
            baseSnapshot.Revision,
            baseSnapshot.SchemaVersion,
            definitions,
            baseSnapshot.Maps,
            baseSnapshot.Assets,
            baseSnapshot.Rules,
            baseSnapshot.Localization);
        var gateway = new FakeContentStore { BaseSnapshot = snapshot };
        using var session = new EditorWorkspaceSession(snapshot, gateway);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = DefinitionEditorKind.Npc;

        Assert.Equal(dialogueId, module.NpcForm.Conversation.SelectedId);
        Assert.True(module.NpcForm.TryBuild(out NpcDefinition? built, out var issues));
        Assert.Empty(issues);
        Assert.Equal(dialogueId, built!.Conversation);

        module.Save();

        Assert.True(session.TryGetDraftSnapshot(out var draft));
        Assert.True(draft!.Definitions.Npcs.TryGet(EditorTestData.NpcId, out var saved));
        Assert.Equal(dialogueId, saved.Conversation);
    }

    [Fact]
    public void ClassForm_ListsDraftMapsInTheStartMapPicker()
    {
        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = DefinitionEditorKind.Class;

        ClassDefinitionFormViewModel form = module.ClassForm;
        Assert.Equal(EditorTestData.ClassId, form.Id);
        Assert.Single(form.StartMap.Options);
        Assert.Equal(EditorTestData.MapId, form.StartMap.SelectedId);
        Assert.True(form.AllowsMale);
        Assert.True(form.AllowsFemale);

        Assert.True(form.TryBuild(out ClassDefinition? built, out var issues));
        Assert.Empty(issues);
        Assert.Equal(EditorTestData.MapId, built!.StartMap);
        Assert.Equal(Gender.Unisex, built.AllowedGenders);
    }

    [Fact]
    public void NewDefinition_BlocksSaveAndSurfacesAFormDiagnosticWithASource()
    {
        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = DefinitionEditorKind.Item;

        module.StartNew();
        ItemDefinitionFormViewModel form = module.ItemForm;
        Assert.True(form.IsNew);
        Assert.NotEqual(Guid.Empty, form.Id.Value);
        Assert.Empty(session.Diff().Changes);

        module.Save();

        Assert.False(session.HasChanges);
        Assert.Empty(session.Diff().Changes);
        Assert.Contains(
            module.EditorDiagnostics,
            diagnostic => diagnostic.Code == DefinitionFormIssue.RequiredAsset
                && diagnostic.Source == FormattableString.Invariant($"item/{form.Id.Value:D}"));
    }

    [Fact]
    public void CreateUpdateRemove_StageTypedDefinitionEdits()
    {
        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = DefinitionEditorKind.Item;

        module.StartNew();
        var id = module.ItemForm.Id.Value;
        module.ItemForm.Name = "item.test.name";
        module.ItemForm.Icon.Select(EditorTestData.IconId);
        module.ItemForm.Price = 3;
        module.Save();

        DocumentChange created = Assert.Single(session.Diff().Changes, static change => change.Path.Kind == DocumentKind.Definition);
        Assert.Equal(ChangeKind.Added, created.Kind);
        Assert.Equal(DefinitionKind.Item, created.Path.DefinitionKind);
        Assert.Equal(id, created.Path.Id);

        session.Undo();
        Assert.Empty(session.Diff().Changes);
        module.SelectedDefinition = module.Definitions.Single(
            entry => entry.Id == EditorTestData.ItemId.Value);
        module.ItemForm.Price = 9;
        module.Save();

        DocumentChange updated = Assert.Single(session.Diff().Changes);
        Assert.Equal(ChangeKind.Modified, updated.Kind);
        Assert.Equal(EditorTestData.ItemId.Value, updated.Path.Id);

        module.Delete();

        DocumentChange removed = Assert.Single(session.Diff().Changes);
        Assert.Equal(ChangeKind.Removed, removed.Kind);
        Assert.Equal(EditorTestData.ItemId.Value, removed.Path.Id);
    }

    [Fact]
    public void UndoAndRedo_ReplayDefinitionEdits()
    {
        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = DefinitionEditorKind.Item;

        module.StartNew();
        module.ItemForm.Name = "item.test.name";
        module.ItemForm.Icon.Select(EditorTestData.IconId);
        module.Save();

        Assert.Equal(2, session.Diff().Changes.Length);
        Assert.True(session.CanUndo);

        session.Undo();
        Assert.Empty(session.Diff().Changes);

        session.Redo();
        DocumentChange redone = Assert.Single(session.Diff().Changes, static change => change.Path.Kind == DocumentKind.Definition);
        Assert.Equal(ChangeKind.Added, redone.Kind);
        Assert.Equal(DefinitionKind.Item, redone.Path.DefinitionKind);
    }

    [Fact]
    public async Task Publish_ReplaysDefinitionEditsInApplicationOrder()
    {
        using var session = CreateSession(out var gateway);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = DefinitionEditorKind.Item;

        module.StartNew();
        module.ItemForm.Name = "item.test.name";
        module.ItemForm.Icon.Select(EditorTestData.IconId);
        module.ItemForm.Price = 3;
        module.Save();
        module.ItemForm.Price = 7;
        module.Save();

        module.SelectedKind = DefinitionEditorKind.Npc;
        module.Delete();

        var edits = session.Edits;
        EditorSaveResult result = await session.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorSaveOutcome.Saved, result.Outcome);
        Assert.Collection(
            edits,
            edit => Assert.IsType<SetLocalizationEdit>(edit),
            edit =>
            {
                var add = Assert.IsType<AddDefinitionEdit<ItemDefinition>>(edit);
                Assert.Equal(3, add.Definition.Price);
            },
            edit =>
            {
                var update = Assert.IsType<UpdateDefinitionEdit<ItemDefinition>>(edit);
                Assert.Equal(7, update.Definition.Price);
            },
            edit =>
            {
                var remove = Assert.IsType<RemoveDefinitionEdit<NpcDefinition>>(edit);
                Assert.Equal(EditorTestData.NpcId, remove.Id);
            });
    }

    [Fact]
    public void Diagnostics_UseTheDefinitionSourceAndNeverDuplicateValidatorRules()
    {
        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = DefinitionEditorKind.Npc;

        module.StartNew();
        module.Save();

        Assert.NotEmpty(module.EditorDiagnostics);
        Assert.All(
            module.EditorDiagnostics,
            diagnostic =>
            {
                Assert.StartsWith("definition.editor.", diagnostic.Code, StringComparison.Ordinal);
                Assert.NotNull(diagnostic.Source);
                Assert.StartsWith("npc/", diagnostic.Source, StringComparison.Ordinal);
            });
    }

    [Fact]
    public void ShopStockAndNpcLoot_AreEditedAsRowsThatNameTheirItem()
    {
        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.Select(DocumentPath.Definition(EditorTestData.ShopId));
        var stock = module.ShopForm.Stock;
        var before = stock.Rows.Count;

        stock.AddCommand.Execute(null);
        stock.Rows[before].Item.Select(EditorTestData.ItemId);
        stock.Rows[before].First = 33;
        module.Save();

        module.Select(DocumentPath.Definition(EditorTestData.NpcId));
        var loot = module.NpcForm.Loot;
        loot.Rows[0].First = 250;
        module.Save();

        Assert.True(session.TryGetDraftSnapshot(out var draft));
        Assert.Equal(33, draft!.Definitions.Shops.Get(EditorTestData.ShopId).Items[before].BuyPrice);
        Assert.Equal(250, draft.Definitions.Npcs.Get(EditorTestData.NpcId).Drops[0].ChancePerMille);
    }

    [Fact]
    public void SelectedKindIndex_MapsEveryTabToItsForm()
    {
        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);

        Assert.Equal(
            [DefinitionEditorKind.Class, DefinitionEditorKind.Item, DefinitionEditorKind.Npc, DefinitionEditorKind.Shop],
            module.Kinds);

        module.SelectedKindIndex = 0;
        Assert.Equal(DefinitionEditorKind.Class, module.SelectedKind);
        Assert.True(module.IsClassKind);
        Assert.False(module.IsItemKind);
        Assert.False(module.IsNpcKind);
        Assert.Equal(EditorTestData.ClassId, module.ClassForm.Id);

        module.SelectedKindIndex = 1;
        Assert.Equal(DefinitionEditorKind.Item, module.SelectedKind);
        Assert.True(module.IsItemKind);
        Assert.False(module.IsClassKind);
        Assert.Equal(EditorTestData.ItemId, module.ItemForm.Id);

        module.SelectedKindIndex = 2;
        Assert.Equal(DefinitionEditorKind.Npc, module.SelectedKind);
        Assert.True(module.IsNpcKind);
        Assert.False(module.IsItemKind);
        Assert.Equal(EditorTestData.NpcId, module.NpcForm.Id);
    }

    [Fact]
    public void UnrelatedSessionChange_KeepsUnsavedFormInput()
    {
        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = DefinitionEditorKind.Item;
        var identity = module.ItemForm.Id;

        module.ItemForm.Name = "item.draft.name";
        module.ItemForm.Price = 42;
        session.Apply(EditorTestData.LocalizationEdit());

        Assert.Equal(identity, module.ItemForm.Id);
        Assert.Equal("item.draft.name", module.ItemForm.Name);
        Assert.Equal(42, module.ItemForm.Price);
    }

    [Fact]
    public void UndoOfTheEditedDefinition_ReloadsTheForm()
    {
        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = DefinitionEditorKind.Item;

        module.ItemForm.Price = 99;
        module.Save();
        Assert.Equal(99, module.ItemForm.Price);

        session.Undo();

        Assert.Equal(5, module.ItemForm.Price);
        Assert.Equal(EditorTestData.ItemId, module.ItemForm.Id);
    }

    [Fact]
    public void UnrelatedSessionChange_KeepsANewDraftIdentity()
    {
        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = DefinitionEditorKind.Item;
        module.StartNew();
        var identity = module.ItemForm.Id;
        Assert.NotEqual(Guid.Empty, identity.Value);

        module.ItemForm.Name = "item.new.name";
        session.Apply(EditorTestData.LocalizationEdit());

        Assert.Equal(identity, module.ItemForm.Id);
        Assert.True(module.ItemForm.IsNew);
        Assert.Equal("item.new.name", module.ItemForm.Name);
    }

    [Fact]
    public void NewNpc_DefaultsToAValidMovementSpeedAndRejectsZero()
    {
        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = DefinitionEditorKind.Npc;
        module.StartNew();

        Assert.Equal(1, module.NpcForm.MovementSpeed);
        module.NpcForm.Name = "npc.test.name";
        module.NpcForm.Sprite.Select(EditorTestData.IconId);
        Assert.True(module.NpcForm.TryBuild(out NpcDefinition? npc, out var issues));
        Assert.Empty(issues);
        Assert.Equal(1, npc!.MovementSpeed);

        module.NpcForm.MovementSpeed = 0;
        Assert.False(module.NpcForm.TryBuild(out _, out var invalid));
        Assert.Contains(invalid, issue => issue.Code == DefinitionFormIssue.InvalidValue);
    }

    [Fact]
    public void Select_RevealsTheDefinitionDocument()
    {
        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);

        Assert.True(module.Select(DocumentPath.Definition(EditorTestData.NpcId)));
        Assert.Equal(DefinitionEditorKind.Npc, module.SelectedKind);
        Assert.Equal(EditorTestData.NpcId.Value, module.SelectedDefinition!.Id);
        Assert.Equal(EditorTestData.NpcId, module.NpcForm.Id);

        Assert.True(module.Select(DocumentPath.Definition(EditorTestData.ItemId)));
        Assert.Equal(DefinitionEditorKind.Item, module.SelectedKind);
        Assert.Equal(EditorTestData.ItemId, module.ItemForm.Id);

        Assert.True(module.Select(DocumentPath.Definition(EditorTestData.ShopId)));
        Assert.Equal(EditorTestData.ShopId, module.ShopForm.Id);
        Assert.False(module.Select(DocumentPath.Rules()));
    }

    private static EditorWorkspaceSession CreateSession(out FakeContentStore gateway)
    {
        var snapshot = EditorTestData.DefinitionBase();
        gateway = new FakeContentStore { BaseSnapshot = snapshot };
        return new EditorWorkspaceSession(snapshot, gateway);
    }
}
