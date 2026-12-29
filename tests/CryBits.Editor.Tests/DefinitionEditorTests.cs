using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Spells;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Definitions.Statuses;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Diffs;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Tests;

/// <summary>
/// The definition editors: generated forms, typed reference pickers, list rows, typed edits, undo/redo,
/// and the publish replay.
/// </summary>
public sealed class DefinitionEditorTests
{
    [Fact]
    public void ItemForm_MapsTheTypedDefinitionIntoTheGeneratedFormAndBack()
    {
        using var session = CreateSession(out var gateway);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = ContentType.Of<ItemDefinition>();

        var form = module.Form<ItemDefinition>();
        Assert.Equal(EditorTestData.ItemId.Value, form.Id);
        Assert.False(form.IsNew);
        Assert.Equal("Potion", form.GetValue("Name"));
        Assert.Equal(ItemKind.Consumable, form.GetValue("Kind"));
        Assert.Equal(true, form.GetValue("Stackable"));
        Assert.Equal(10, form.GetValue("MaxStack"));
        Assert.Equal(5, form.GetValue("Price"));
        Assert.Equal(
            EditorTestData.IconId.Value.ToString("D"),
            Assert.IsType<ReferenceChoice>(form.GetValue("Icon")).Id
        );
        Assert.Single(form.ChoicesOf("RequiredClass"), choice =>
            choice.Id == EditorTestData.ClassId.Value.ToString("D")
        );
        var modifiers = Assert.IsType<PropertyGridListValue>(form.GetValue("Modifiers"));
        Assert.Single(modifiers.Rows);
        var effects = Assert.IsType<PropertyGridListValue>(form.GetValue("Effects"));
        Assert.Single(effects.Rows);
        Assert.False(session.HasChanges);
        Assert.Empty(gateway.Saved);

        form.SelectReference("RequiredClass", EditorTestData.ClassId.Value);
        Assert.True(session.HasChanges);
        Assert.True(session.TryGetDraftSnapshot(out var draft));
        Assert.True(draft!.Definitions.Items.TryGet(EditorTestData.ItemId, out var edited));
        Assert.Equal(EditorTestData.ClassId, edited.RequiredClass);
        Assert.Equal(EditorTestData.IconId, edited.Icon);
        Assert.Single(edited.Modifiers);
        Assert.Single(edited.Effects);

        session.Undo();
        Assert.False(session.HasChanges);
        Assert.Null(form.Record is ItemDefinition item ? item.RequiredClass : null);
    }

    [Fact]
    public void ItemForm_PreservesEffectOrderAcrossSupportedAndPreservedEffects()
    {
        var baseSnapshot = EditorTestData.DefinitionBase();
        ImmutableArray<Effect> effects =
        [
            new HealEffect(10),
            new PreservedEffect(2),
            new ChangeVitalEffect(VitalKind.Mp, 4),
            new PreservedEffect(7),
        ];
        var definitions = baseSnapshot.Definitions;
        var snapshot = baseSnapshot.WithDefinitions(
            new DefinitionSet(
                definitions.Classes,
                new DefinitionCatalog<ItemDefinition>([
                    .. definitions.Items.Items.Select(item =>
                        item.Id == EditorTestData.ItemId ? item with { Effects = effects } : item
                    ),
                ]),
                definitions.Npcs,
                definitions.Shops,
                definitions.Tilesets
            )
        );
        using var session = new ProjectSession(snapshot, new FakeContentStore { BaseSnapshot = snapshot });
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = ContentType.Of<ItemDefinition>();

        var form = module.Form<ItemDefinition>();
        var listed = Assert.IsType<PropertyGridListValue>(form.GetValue("Effects"));
        Assert.Equal(4, listed.Rows.Count);
        var amount = form.Field("Effects").ListColumns!.Select(static column => column.Name).ToList().IndexOf("Amount");
        var rows = listed.Rows.Select(static row => new PropertyGridListRow([.. row.Values])).ToArray();
        rows[0].Values[amount] = 12L;
        // Moving a module effect keeps it: its authored value travels with the row.
        (rows[2], rows[3]) = (rows[3], rows[2]);
        form.SetValue("Effects", new PropertyGridListValue(rows));

        Assert.True(session.TryGetDraftSnapshot(out var draft));
        Assert.True(draft!.Definitions.Items.TryGet(EditorTestData.ItemId, out var built));
        Assert.Equal(
            [
                new HealEffect(12),
                new PreservedEffect(2),
                new PreservedEffect(7),
                new ChangeVitalEffect(VitalKind.Mp, 4),
            ],
            built.Effects
        );
    }

    private sealed record PreservedEffect(int Power) : Effect
    {
        public override string Type => "mygame.preserved";
    }

    [Fact]
    public void NpcForm_UsesTheSpriteAndShopPickers()
    {
        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = ContentType.Of<NpcDefinition>();

        var form = module.Form<NpcDefinition>();
        Assert.Equal(EditorTestData.NpcId.Value, form.Id);
        Assert.Equal(
            EditorTestData.IconId.Value.ToString("D"),
            Assert.IsType<ReferenceChoice>(form.GetValue("Sprite")).Id
        );
        Assert.Single(form.ChoicesOf("Shop"), choice => choice.Id == EditorTestData.ShopId.Value.ToString("D"));
        Assert.Equal(
            EditorTestData.ShopId.Value.ToString("D"),
            Assert.IsType<ReferenceChoice>(form.GetValue("Shop")).Id
        );
        Assert.Equal("Squeak", form.GetValue("Dialogue"));
        Assert.Single(Assert.IsType<PropertyGridListValue>(form.GetValue("Drops")).Rows);
        Assert.Equal(typeof(NpcBehavior), form.Field("Behavior").ValueType);
        Assert.Contains("Wander", Enum.GetNames<NpcBehavior>());
    }

    [Fact]
    public void NpcForm_PreservesTheConversationReference()
    {
        var baseSnapshot = EditorTestData.DefinitionBase();
        var dialogueId = new ContentId<DialogueDefinition>(Guid.Parse("44444444-0000-4000-8000-000000000044"));
        var dialogue = new DialogueDefinition
        {
            Id = dialogueId,
            Name = LocalizationKey.Empty,
            Nodes = [new DialogueNode { Key = "start", Text = new LocalizationKey("npc.test.dialogue") }],
        };
        var npcs = baseSnapshot
            .Definitions.Npcs.Items.Select(candidate =>
                candidate.Id == EditorTestData.NpcId ? candidate with { Conversation = dialogueId } : candidate
            )
            .ToArray();
        var definitions = new DefinitionSet(
            baseSnapshot.Definitions.Classes,
            baseSnapshot.Definitions.Items,
            new DefinitionCatalog<NpcDefinition>(npcs),
            baseSnapshot.Definitions.Shops,
            baseSnapshot.Definitions.Tilesets
        )
        {
            Dialogues = new DefinitionCatalog<DialogueDefinition>([dialogue]),
        };
        var snapshot = new ContentSnapshot(
            baseSnapshot.Revision,
            baseSnapshot.SchemaVersion,
            definitions,
            baseSnapshot.Maps,
            baseSnapshot.Assets,
            baseSnapshot.Rules,
            baseSnapshot.Localization
        );
        var gateway = new FakeContentStore { BaseSnapshot = snapshot };
        using var session = new ProjectSession(snapshot, gateway);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = ContentType.Of<NpcDefinition>();

        Assert.Equal(
            dialogueId.Value.ToString("D"),
            Assert.IsType<ReferenceChoice>(module.Form<NpcDefinition>().GetValue("Conversation")).Id
        );
        Assert.Contains(module.Form<NpcDefinition>().ChoicesOf("Conversation"), choice =>
            choice.Id == dialogueId.Value.ToString("D")
        );

        module.Form<NpcDefinition>().SetValue("Dialogue", "Say hello.");

        Assert.True(session.TryGetDraftSnapshot(out var draft));
        Assert.True(draft!.Definitions.Npcs.TryGet(EditorTestData.NpcId, out var saved));
        Assert.Equal(dialogueId, saved.Conversation);
        Assert.Equal("Say hello.", draft.Localization.Get(saved.Dialogue!.Value));
    }

    [Fact]
    public void ClassForm_ListsDraftMapsInTheStartMapPicker()
    {
        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = ContentType.Of<ClassDefinition>();

        var form = module.Form<ClassDefinition>();
        Assert.Equal(EditorTestData.ClassId.Value, form.Id);
        Assert.Single(form.ChoicesOf("StartMap"), choice => choice.Id == EditorTestData.MapId.Value.ToString("D"));
        Assert.Equal(
            EditorTestData.MapId.Value.ToString("D"),
            Assert.IsType<ReferenceChoice>(form.GetValue("StartMap")).Id
        );
        Assert.True((bool)form.GetValue("AllowsMale")!);
        Assert.True((bool)form.GetValue("AllowsFemale")!);
        var definition = Assert.IsType<ClassDefinition>(form.Record);
        Assert.Equal(Gender.Unisex, definition.AllowedGenders);

        form.SetValue("AllowsMale", false);
        Assert.Equal(Gender.Female, Assert.IsType<ClassDefinition>(form.Record).AllowedGenders);
        session.Undo();
        Assert.Equal(Gender.Unisex, Assert.IsType<ClassDefinition>(form.Record).AllowedGenders);
    }

    [Fact]
    public void NewDefinition_IsNotStagedUntilAFieldIsEditedAndReportsValidation()
    {
        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = ContentType.Of<ItemDefinition>();

        module.StartNew();
        var form = module.Form<ItemDefinition>();
        Assert.True(form.IsNew);
        Assert.NotEqual(Guid.Empty, form.Id);
        Assert.Empty(session.Diff().Changes);

        Assert.Empty(module.EditorDiagnostics);
        form.SetValue("Name", "Potion of speed");
        Assert.False(form.IsNew);
        Assert.Contains(session.Edits, edit =>
            edit is AddDefinitionEdit<ItemDefinition> added && added.Definition.Id.Value == form.Id
        );
        Assert.Contains(module.EditorDiagnostics, diagnostic =>
            diagnostic.Code == DefinitionFormIssue.RequiredAsset
            && diagnostic.Source == FormattableString.Invariant($"item/{form.Id:D}")
        );

        var adapter = form.Adapter!;
        var price = adapter.GetProperties()["Price"]!;
        var exception = Assert.Throws<ArgumentException>(() => price.SetValue(adapter, -4));
        Assert.Contains("Price", exception.Message, StringComparison.Ordinal);
        Assert.Equal(0, form.GetValue("Price"));
    }

    [Fact]
    public void CreateUpdateRemove_StageTypedDefinitionEdits()
    {
        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = ContentType.Of<ItemDefinition>();

        module.StartNew();
        var id = module.Form<ItemDefinition>().Id;
        module.Form<ItemDefinition>().SetValue("Price", 3);
        Assert.True(session.TryGetDraftSnapshot(out var draft));
        Assert.Equal(3, draft!.Definitions.Items.Get(new ContentId<ItemDefinition>(id)).Price);

        var created = Assert.Single(session.Diff().Changes, static change =>
            change.Path.Kind == DocumentKind.Definition
        );
        Assert.Equal(ChangeKind.Added, created.Kind);
        Assert.Equal(ContentType.Of<ItemDefinition>(), created.Path.Type);
        Assert.Equal(id, created.Path.Id);

        module.SelectedDefinition = module.Definitions.Single(entry => entry.Id == EditorTestData.ItemId.Value);
        module.Form<ItemDefinition>().SetValue("Price", 9);
        var updated = Assert.Single(session.Diff().Changes, change =>
            change.Path.Kind == DocumentKind.Definition && change.Path.Id == EditorTestData.ItemId.Value
        );
        Assert.Equal(ChangeKind.Modified, updated.Kind);
        Assert.Equal(EditorTestData.ItemId.Value, updated.Path.Id);

        module.Delete();
        var removed = Assert.Single(session.Diff().Changes, change =>
            change.Path.Kind == DocumentKind.Definition && change.Path.Id == EditorTestData.ItemId.Value
        );
        Assert.Equal(ChangeKind.Removed, removed.Kind);
    }

    [Fact]
    public void UndoAndRedo_ReplayDefinitionEdits()
    {
        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = ContentType.Of<ItemDefinition>();

        module.StartNew();
        module.Form<ItemDefinition>().SetValue("Name", "item.test.name");
        module.Form<ItemDefinition>().SetValue("Price", 3);

        Assert.Contains(session.Diff().Changes, static change => change.Path.Kind == DocumentKind.Definition);
        Assert.True(session.CanUndo);

        session.Undo();
        session.Undo();
        Assert.Empty(session.Diff().Changes);

        session.Redo();
        var redone = Assert.Single(session.Diff().Changes, static change =>
            change.Path.Kind == DocumentKind.Definition
        );
        Assert.Equal(ChangeKind.Added, redone.Kind);
        Assert.Equal(ContentType.Of<ItemDefinition>(), redone.Path.Type);
    }

    [Fact]
    public async Task Publish_ReplaysDefinitionEditsInApplicationOrder()
    {
        using var session = CreateSession(out var gateway);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = ContentType.Of<ItemDefinition>();

        module.StartNew();
        var id = module.Form<ItemDefinition>().Id;
        module.Form<ItemDefinition>().SetValue("Name", "item.test.name");
        module.Form<ItemDefinition>().SelectReference("Icon", EditorTestData.IconId.Value);
        module.Form<ItemDefinition>().SetValue("Price", 3);
        module.Form<ItemDefinition>().SetValue("Price", 7);

        module.SelectedKind = ContentType.Of<NpcDefinition>();
        module.Delete();

        var edits = session.Edits;
        var result = await session.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        Assert.Contains(edits, static edit => edit is SetLocalizationEdit);
        Assert.Contains(edits, edit =>
            edit is AddDefinitionEdit<ItemDefinition> added
            && added.Definition.Id.Value == id
            && added.Definition.Price == 0
        );
        Assert.Contains(edits, edit =>
            edit is UpdateDefinitionEdit<ItemDefinition> updated && updated.Definition.Price == 7
        );
        Assert.Contains(edits, edit =>
            edit is RemoveDefinitionEdit<NpcDefinition> removed && removed.Id == EditorTestData.NpcId
        );
    }

    [Fact]
    public void Diagnostics_UseTheDefinitionSourceAndNeverDuplicateValidatorRules()
    {
        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = ContentType.Of<NpcDefinition>();

        module.StartNew();
        module.Form<NpcDefinition>().SetValue("Name", "Rat");

        Assert.NotEmpty(module.EditorDiagnostics);
        Assert.All(module.EditorDiagnostics, diagnostic =>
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

        var shopForm = module.Form<ShopDefinition>();
        var stock = Assert.IsType<PropertyGridListValue>(shopForm.GetValue("Items"));
        var before = stock.Rows.Count;
        var rows = stock
            .Rows.Select(static row => new PropertyGridListRow([.. row.Values]))
            .Append(
                new PropertyGridListRow([
                    new ReferenceChoice(EditorTestData.ItemId.Value.ToString("D"), "Potion"),
                    33,
                    5,
                ])
            )
            .ToArray();
        shopForm.SetValue("Items", new PropertyGridListValue(rows));

        module.Select(DocumentPath.Definition(EditorTestData.NpcId));
        var loot = Assert.IsType<PropertyGridListValue>(module.Form<NpcDefinition>().GetValue("Drops"));
        var lootRows = loot.Rows.Select(static row => new PropertyGridListRow([.. row.Values])).ToArray();
        lootRows[0].Values[1] = 250;
        module.Form<NpcDefinition>().SetValue("Drops", new PropertyGridListValue(lootRows));

        Assert.True(session.TryGetDraftSnapshot(out var draft));
        Assert.Equal(33, draft!.Definitions.Shops.Get(EditorTestData.ShopId).Items[before].BuyPrice);
        Assert.Equal(250, draft.Definitions.Npcs.Get(EditorTestData.NpcId).Drops[0].ChancePerMille);
    }

    [Fact]
    public void StatsPage_ShowsALiveExampleCharacterAndWhoUsesTheStat()
    {
        var baseSnapshot = EditorTestData.DefinitionBase();
        var luck = new StatDefinition
        {
            Id = new ContentId<StatDefinition>(Guid.Parse("92000000-0000-4000-8000-000000000001")),
            Key = "luck",
            Name = new LocalizationKey("stat.luck.name"),
            StartingValue = 1,
            Maximum = 99,
        };
        var maxLuck = new StatDefinition
        {
            Id = new ContentId<StatDefinition>(Guid.Parse("92000000-0000-4000-8000-000000000002")),
            Key = "max_luck",
            Name = new LocalizationKey("stat.max_luck.name"),
            Formula = "luck * 2 + level",
            Minimum = 0,
            Maximum = 999,
        };
        var item = baseSnapshot.Definitions.Items.Get(EditorTestData.ItemId) with
        {
            StatModifiers = [new StatModifier("luck", 2)],
        };
        var definitions = new DefinitionSet(
            baseSnapshot.Definitions.Classes,
            new DefinitionCatalog<ItemDefinition>([item]),
            baseSnapshot.Definitions.Npcs,
            baseSnapshot.Definitions.Shops,
            baseSnapshot.Definitions.Tilesets
        ) with
        {
            Stats = new DefinitionCatalog<StatDefinition>([luck, maxLuck]),
        };
        var snapshot = baseSnapshot.WithDefinitions(definitions);
        using var session = new ProjectSession(snapshot, new FakeContentStore { BaseSnapshot = snapshot });
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = ContentType.Of<StatDefinition>();
        module.SelectedDefinition = module.Definitions.First(entry => entry.Id == luck.Id.Value);

        Assert.True(module.IsStatKind);
        Assert.Contains(module.StatExamples, static row => row.Name == "stat.strength.name" && row.Value == "1");
        Assert.Contains(module.StatExamples, static row => row.Name == "stat.luck.name" && row.Value == "1");
        Assert.Contains(module.StatExamples, static row => row.Name == "stat.max_luck.name" && row.Value == "3");
        Assert.Contains(module.StatUsages, static usage => usage == "Item: Potion");
        Assert.Contains(module.StatUsages, static usage => usage == "Stat: stat.max_luck.name (formula)");
    }

    [Fact]
    public void SelectedKindIndex_MapsEveryTabToItsForm()
    {
        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);

        Assert.Equal(
            [
                ContentType.Of<ClassDefinition>(),
                ContentType.Of<ItemDefinition>(),
                ContentType.Of<NpcDefinition>(),
                ContentType.Of<ShopDefinition>(),
                ContentType.Of<DialogueDefinition>(),
                ContentType.Of<QuestDefinition>(),
                ContentType.Of<StatDefinition>(),
                ContentType.Of<VitalDefinition>(),
                ContentType.Of<EquipmentSlotDefinition>(),
                ContentType.Of<ItemCategoryDefinition>(),
                ContentType.Of<DamageTypeDefinition>(),
                ContentType.Of<RarityDefinition>(),
                ContentType.Of<WeatherDefinition>(),
                ContentType.Of<VariableDefinition>(),
                ContentType.Of<StatusDefinition>(),
                ContentType.Of<SpellDefinition>(),
                ContentType.Of<AreaDefinition>(),
                ContentType.Of<SummonDefinition>(),
                ContentType.Of<LootTableDefinition>(),
                ContentType.Of<VisualEffectDefinition>(),
                ContentType.Of<BankDefinition>(),
                ContentType.Of<CutsceneDefinition>(),
                ContentType.Of<EmoteDefinition>(),
                ContentType.Of<ChatChannelDefinition>(),
                ContentType.Of<CraftingStationDefinition>(),
                ContentType.Of<ProfessionDefinition>(),
                ContentType.Of<RecipeDefinition>(),
                ContentType.Of<GatheringDefinition>(),
                ContentType.Of<StaffRoleDefinition>(),
                ContentType.Of<EventDefinition>(),
            ],
            module.Kinds
        );

        module.SelectedKindIndex = 0;
        Assert.Equal(ContentType.Of<ClassDefinition>(), module.SelectedKind);
        Assert.Equal(EditorTestData.ClassId.Value, module.Form<ClassDefinition>().Id);

        module.SelectedKindIndex = 1;
        Assert.Equal(ContentType.Of<ItemDefinition>(), module.SelectedKind);
        Assert.Equal(EditorTestData.ItemId.Value, module.Form<ItemDefinition>().Id);

        module.SelectedKindIndex = 2;
        Assert.Equal(ContentType.Of<NpcDefinition>(), module.SelectedKind);
        Assert.Equal(EditorTestData.NpcId.Value, module.Form<NpcDefinition>().Id);

        module.SelectedKindIndex = 4;
        Assert.Equal(ContentType.Of<DialogueDefinition>(), module.SelectedKind);
        Assert.True(module.IsDialogueKind);
        Assert.NotEqual(Guid.Empty, module.DialogueForm.Id);

        module.SelectedKindIndex = 5;
        Assert.Equal(ContentType.Of<QuestDefinition>(), module.SelectedKind);
        Assert.NotEqual(Guid.Empty, module.Form<QuestDefinition>().Id);

        module.SelectedKindIndex = 28;
        Assert.Equal(ContentType.Of<StaffRoleDefinition>(), module.SelectedKind);
        Assert.NotEqual(Guid.Empty, module.Form<StaffRoleDefinition>().Id);
    }

    [Fact]
    public void UnrelatedSessionChange_KeepsTheSelectedFormAndDraftIdentity()
    {
        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = ContentType.Of<ItemDefinition>();
        var identity = module.Form<ItemDefinition>().Id;

        session.Apply(EditorTestData.LocalizationEdit());

        Assert.Equal(identity, module.Form<ItemDefinition>().Id);
        Assert.Equal(5, module.Form<ItemDefinition>().GetValue("Price"));

        module.StartNew();
        var newId = module.Form<ItemDefinition>().Id;
        session.Apply(EditorTestData.LocalizationEdit());
        Assert.Equal(newId, module.Form<ItemDefinition>().Id);
        Assert.True(module.Form<ItemDefinition>().IsNew);
    }

    [Fact]
    public void UndoOfTheEditedDefinition_ReloadsTheForm()
    {
        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = ContentType.Of<ItemDefinition>();

        module.Form<ItemDefinition>().SetValue("Price", 99);
        Assert.Equal(99, module.Form<ItemDefinition>().GetValue("Price"));

        session.Undo();

        Assert.Equal(5, module.Form<ItemDefinition>().GetValue("Price"));
        Assert.Equal(EditorTestData.ItemId.Value, module.Form<ItemDefinition>().Id);
    }

    [Fact]
    public void NewNpc_DefaultsToAValidMovementSpeedAndRejectsZero()
    {
        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = ContentType.Of<NpcDefinition>();
        module.StartNew();

        Assert.Equal(1, module.Form<NpcDefinition>().GetValue("MovementSpeed"));
        var exception = Assert.Throws<ArgumentException>(() =>
            module.Form<NpcDefinition>().SetValue("MovementSpeed", 0)
        );
        Assert.Contains("Movement speed", exception.Message, StringComparison.Ordinal);
        Assert.Equal(1, module.Form<NpcDefinition>().GetValue("MovementSpeed"));
    }

    [Fact]
    public void Select_RevealsTheDefinitionDocument()
    {
        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);

        Assert.True(module.Select(DocumentPath.Definition(EditorTestData.NpcId)));
        Assert.Equal(ContentType.Of<NpcDefinition>(), module.SelectedKind);
        Assert.Equal(EditorTestData.NpcId.Value, module.SelectedDefinition!.Id);
        Assert.Equal(EditorTestData.NpcId.Value, module.Form<NpcDefinition>().Id);

        Assert.True(module.Select(DocumentPath.Definition(EditorTestData.ItemId)));
        Assert.Equal(ContentType.Of<ItemDefinition>(), module.SelectedKind);
        Assert.Equal(EditorTestData.ItemId.Value, module.Form<ItemDefinition>().Id);

        Assert.True(module.Select(DocumentPath.Definition(EditorTestData.ShopId)));
        Assert.Equal(EditorTestData.ShopId.Value, module.Form<ShopDefinition>().Id);
        Assert.False(module.Select(DocumentPath.Rules()));
    }

    [Fact]
    public void GeneratedForm_UsesLabelsHelpRangesAndSearchableReferenceChoices()
    {
        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel(assetName: _ => "health-potion.png");
        module.AttachSession(session);
        module.SelectedKind = ContentType.Of<ItemDefinition>();

        var adapter = module.Form<ItemDefinition>().Adapter!;
        var icon = adapter.GetProperties()["Icon"]!;
        Assert.Equal("Icon", icon.DisplayName);
        Assert.Contains("picture", icon.Description, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Appearance", icon.Category);
        var choices = Assert.IsAssignableFrom<IEnumerable<ReferenceChoice>>(
            module.Form<ItemDefinition>().Field("Icon").Choices
        );
        Assert.Contains(choices, choice =>
            choice.Id == EditorTestData.IconId.Value.ToString("D") && choice.Label == "health-potion.png"
        );

        var maxStack = adapter.GetProperties()["MaxStack"]!;
        var range = Assert.Single(maxStack.Attributes.OfType<System.ComponentModel.DataAnnotations.RangeAttribute>());
        Assert.Equal(1m, Convert.ToDecimal(range.Minimum));
    }

    [Fact]
    public void ModuleCanReplaceAFieldAndAWholeForm()
    {
        var registry = DefinitionFormRegistry.CreateDefault();
        registry.ReplaceField<ItemDefinition>(
            "Price",
            new DefinitionFieldSpec
            {
                Name = "Price",
                DisplayName = "Gold cost",
                Category = "Trade",
                Description = "What the merchant charges.",
                ValueType = typeof(int),
                Kind = DefinitionFieldKind.Integer,
                Getter = record => ((ItemDefinition)record).Price,
                Setter = (record, value) => ((ItemDefinition)record) with { Price = (int)value! },
                Attributes = [new System.ComponentModel.DataAnnotations.RangeAttribute(0, 100000)],
            }
        );

        using var session = CreateSession(out _);
        using var module = new DefinitionEditorViewModel(registry: registry);
        module.AttachSession(session);
        module.SelectedKind = ContentType.Of<ItemDefinition>();

        Assert.Equal("Gold cost", module.Form<ItemDefinition>().Adapter!.GetProperties()["Price"]!.DisplayName);

        var custom = DefinitionFormSchema.Create(
            typeof(ItemDefinition),
            [
                new DefinitionFieldSpec
                {
                    Name = "Name",
                    DisplayName = "Name",
                    ValueType = typeof(string),
                    Kind = DefinitionFieldKind.LocalizationText,
                    Getter = record => ((ItemDefinition)record).Name,
                    Setter = (record, value) =>
                        ((ItemDefinition)record) with
                        {
                            Name = (LocalizationKey)(value ?? LocalizationKey.Empty),
                        },
                    IsRequired = true,
                    LocalizationPrefix = "item",
                    LocalizationSuffix = "name",
                },
            ]
        );
        registry.RegisterForm<ItemDefinition>(custom);
        using var narrowed = new DefinitionEditorViewModel(registry: registry);
        narrowed.AttachSession(session);
        narrowed.SelectedKind = ContentType.Of<ItemDefinition>();
        Assert.Single(narrowed.Form<ItemDefinition>().Fields);
        Assert.Equal("Name", narrowed.Form<ItemDefinition>().Fields[0].Name);
    }

    [Fact]
    public void AreaForm_ShowsAndEditsTrapFields()
    {
        var baseSnapshot = EditorTestData.DefinitionBase();
        var id = new ContentId<AreaDefinition>(Guid.Parse("abab0000-0000-4000-8000-000000000001"));
        var trap = new AreaDefinition
        {
            Id = id,
            Name = new LocalizationKey("area.trap.test"),
            Description = new LocalizationKey("area.trap.test.description"),
            IsTrap = true,
            MaxPerOwner = 2,
            DetectionStatusKey = "detect_traps",
            PerceptionStatKey = "will",
            PerceptionDifficulty = 12,
            DetectionRadiusTiles = 6,
            EnterEffects = [new DamageEffect(8)],
        };
        var snapshot = baseSnapshot.WithDefinitions(
            baseSnapshot.Definitions.With(new DefinitionCatalog<AreaDefinition>([trap]))
        );
        using var session = new ProjectSession(snapshot, new FakeContentStore { BaseSnapshot = snapshot });
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = ContentType.Of<AreaDefinition>();
        module.SelectedDefinition = module.Definitions.First(entry => entry.Id == id.Value);

        var form = module.Form<AreaDefinition>();
        Assert.Equal(true, form.GetValue("IsTrap"));
        Assert.Equal(2, form.GetValue("MaxPerOwner"));
        Assert.Equal("detect_traps", form.GetValue("DetectionStatusKey"));
        Assert.Equal("will", form.GetValue("PerceptionStatKey"));
        Assert.Equal(12, form.GetValue("PerceptionDifficulty"));
        Assert.Equal(6, form.GetValue("DetectionRadiusTiles"));

        form.SetValue("MaxPerOwner", 4);
        form.SetValue("IsTrap", false);
        Assert.True(session.TryGetDraftSnapshot(out var draft));
        Assert.Equal(4, draft!.Definitions.Areas.Get(id).MaxPerOwner);
        Assert.False(draft.Definitions.Areas.Get(id).IsTrap);
    }

    [Fact]
    public void SummonForm_ShowsAndEditsSummonFields()
    {
        var baseSnapshot = EditorTestData.DefinitionBase();
        var id = new ContentId<SummonDefinition>(Guid.Parse("cdcd0000-0000-4000-8000-000000000001"));
        var summon = new SummonDefinition
        {
            Id = id,
            Name = new LocalizationKey("summon.test.name"),
            Description = new LocalizationKey("summon.test.description"),
            Npc = EditorTestData.NpcId,
            DurationTicks = 900,
            MaxPerOwner = 2,
            Order = SummonOrder.Stay,
            AttacksOwnerTarget = false,
        };
        var snapshot = baseSnapshot.WithDefinitions(
            baseSnapshot.Definitions.With(new DefinitionCatalog<SummonDefinition>([summon]))
        );
        using var session = new ProjectSession(snapshot, new FakeContentStore { BaseSnapshot = snapshot });
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = ContentType.Of<SummonDefinition>();
        module.SelectedDefinition = module.Definitions.First(entry => entry.Id == id.Value);

        var form = module.Form<SummonDefinition>();
        Assert.Equal(900, form.GetValue("DurationTicks"));
        Assert.Equal(2, form.GetValue("MaxPerOwner"));
        Assert.Equal(SummonOrder.Stay, form.GetValue("Order"));
        Assert.Equal(false, form.GetValue("AttacksOwnerTarget"));
        Assert.Equal(EditorTestData.NpcId.Value.ToString("D"), Assert.IsType<ReferenceChoice>(form.GetValue("Npc")).Id);

        form.SetValue("DurationTicks", 1200);
        form.SetValue("Order", SummonOrder.Follow);
        Assert.True(session.TryGetDraftSnapshot(out var draft));
        Assert.Equal(1200, draft!.Definitions.Get<SummonDefinition>().Get(id).DurationTicks);
        Assert.Equal(SummonOrder.Follow, draft.Definitions.Get<SummonDefinition>().Get(id).Order);
    }

    private static ProjectSession CreateSession(out FakeContentStore gateway)
    {
        var snapshot = EditorTestData.DefinitionBase();
        gateway = new FakeContentStore { BaseSnapshot = snapshot };
        return new ProjectSession(snapshot, gateway);
    }
}
