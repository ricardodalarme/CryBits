using CryBits.Content.Definitions;
using CryBits.Content.Workspace.Diffs;
using CryBits.Content.Workspace.Documents;
using CryBits.Content.Workspace.Editing;
using CryBits.Editors.Modules.Definitions;
using CryBits.Editors.Services;
using Xunit;

namespace CryBits.Editors.Tests;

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
        Assert.Equal("item.test.name", form.NameKey);
        Assert.Equal(ItemKind.Consumable, form.Kind);
        Assert.True(form.Stackable);
        Assert.Equal(10, form.MaxStack);
        Assert.Equal(5, form.Price);
        Assert.Equal(EditorTestData.IconId, form.Icon.SelectedId);
        Assert.Single(form.RequiredClass.Options);
        Assert.Equal(1, form.ModifierCount);
        Assert.Equal(1, form.PotionEffectCount);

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
        Assert.Empty(gateway.UploadedAssets);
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
        Assert.Equal("npc.test.dialogue", form.DialogueKey);
        Assert.Equal(1, form.DropCount);
        Assert.Contains(NpcBehavior.Idle, form.Behaviors);

        Assert.True(form.TryBuild(out NpcDefinition? built, out var issues));
        Assert.Empty(issues);
        Assert.Equal(EditorTestData.ShopId, built!.Shop);
        Assert.Single(built.Drops);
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
        module.ItemForm.NameKey = "item.test.name";
        module.ItemForm.Icon.Select(EditorTestData.IconId);
        module.ItemForm.Price = 3;
        module.Save();

        DocumentChange created = Assert.Single(session.Diff().Changes);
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
        module.ItemForm.NameKey = "item.test.name";
        module.ItemForm.Icon.Select(EditorTestData.IconId);
        module.Save();

        Assert.Single(session.Diff().Changes);
        Assert.True(session.CanUndo);

        session.Undo();
        Assert.Empty(session.Diff().Changes);

        session.Redo();
        DocumentChange redone = Assert.Single(session.Diff().Changes);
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
        module.ItemForm.NameKey = "item.test.name";
        module.ItemForm.Icon.Select(EditorTestData.IconId);
        module.ItemForm.Price = 3;
        module.Save();
        module.ItemForm.Price = 7;
        module.Save();

        module.SelectedKind = DefinitionEditorKind.Npc;
        module.Delete();

        EditorPublishResult result = await session.PublishAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorPublishOutcome.Published, result.Outcome);
        Assert.Collection(
            gateway.LastEdits,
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

    private static EditorWorkspaceSession CreateSession(out FakeContentServiceGateway gateway)
    {
        var snapshot = EditorTestData.DefinitionBase();
        gateway = new FakeContentServiceGateway { BaseSnapshot = snapshot };
        return new EditorWorkspaceSession(snapshot, gateway, "test-editor");
    }
}
