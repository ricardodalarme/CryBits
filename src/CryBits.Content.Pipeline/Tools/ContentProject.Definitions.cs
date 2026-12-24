using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using System.Text.Json.Nodes;

namespace CryBits.Content.Pipeline.Tools;

/// <summary>A list row for one content definition.</summary>
/// <param name="Kind">The definition kind.</param>
/// <param name="Id">The definition identity.</param>
/// <param name="NameKey">The display-name localization key.</param>
/// <param name="NameText">The resolved display text in the fallback locale.</param>
/// <param name="DescriptionKey">The optional description localization key.</param>
/// <param name="DescriptionText">The resolved description text, or <see langword="null"/>.</param>
public sealed record DefinitionSummary(
    DefinitionKind Kind,
    Guid Id,
    string NameKey,
    string NameText,
    string? DescriptionKey,
    string? DescriptionText);

/// <summary>The identity and outcome of adding one definition.</summary>
/// <param name="Id">The identity assigned to the definition.</param>
/// <param name="Result">The save and validation outcome.</param>
public sealed record ContentDefinitionChange(Guid Id, ContentEditResult Result);

public sealed partial class ContentProject
{
    /// <summary>Lists the definitions of the draft, optionally filtered by kind.</summary>
    /// <param name="kind">The kind to list, or <see langword="null"/> for every kind.</param>
    /// <returns>The summaries in deterministic kind and identity order.</returns>
    public IReadOnlyList<DefinitionSummary> ListDefinitions(DefinitionKind? kind = null)
    {
        var snapshot = Snapshot;
        var rows = new List<DefinitionSummary>();
        if (kind is null or DefinitionKind.Class)
        {
            AddRows(rows, DefinitionKind.Class, snapshot.Definitions.Classes.Items, snapshot);
        }

        if (kind is null or DefinitionKind.Item)
        {
            AddRows(rows, DefinitionKind.Item, snapshot.Definitions.Items.Items, snapshot);
        }

        if (kind is null or DefinitionKind.Npc)
        {
            AddRows(rows, DefinitionKind.Npc, snapshot.Definitions.Npcs.Items, snapshot);
        }

        if (kind is null or DefinitionKind.Shop)
        {
            AddRows(rows, DefinitionKind.Shop, snapshot.Definitions.Shops.Items, snapshot);
        }

        if (kind is null or DefinitionKind.Tileset)
        {
            AddRows(rows, DefinitionKind.Tileset, snapshot.Definitions.Tilesets.Items, snapshot);
        }

        if (kind is null or DefinitionKind.Dialogue)
        {
            AddRows(rows, DefinitionKind.Dialogue, snapshot.Definitions.Get<DialogueDefinition>().Items, snapshot);
        }

        if (kind is null or DefinitionKind.Quest)
        {
            AddRows(rows, DefinitionKind.Quest, snapshot.Definitions.Get<QuestDefinition>().Items, snapshot);
        }

        if (kind is null or DefinitionKind.Stat)
        {
            AddRows(rows, DefinitionKind.Stat, snapshot.Definitions.Stats.Items, snapshot);
        }

        if (kind is null or DefinitionKind.Vital)
        {
            AddRows(rows, DefinitionKind.Vital, snapshot.Definitions.Vitals.Items, snapshot);
        }

        if (kind is null or DefinitionKind.EquipmentSlot)
        {
            AddRows(rows, DefinitionKind.EquipmentSlot, snapshot.Definitions.EquipmentSlots.Items, snapshot);
        }

        if (kind is null or DefinitionKind.ItemCategory)
        {
            AddRows(rows, DefinitionKind.ItemCategory, snapshot.Definitions.ItemCategories.Items, snapshot);
        }

        if (kind is null or DefinitionKind.DamageType)
        {
            AddRows(rows, DefinitionKind.DamageType, snapshot.Definitions.DamageTypes.Items, snapshot);
        }

        if (kind is null or DefinitionKind.Rarity)
        {
            AddRows(rows, DefinitionKind.Rarity, snapshot.Definitions.Rarities.Items, snapshot);
        }

        if (kind is null or DefinitionKind.Weather)
        {
            AddRows(rows, DefinitionKind.Weather, snapshot.Definitions.Weathers.Items, snapshot);
        }

        if (kind is null or DefinitionKind.Variable)
        {
            AddRows(rows, DefinitionKind.Variable, snapshot.Definitions.Variables.Items, snapshot);
        }

        if (kind is null or DefinitionKind.VisualEffect)
        {
            AddRows(rows, DefinitionKind.VisualEffect, snapshot.Definitions.VisualEffects.Items, snapshot);
        }

        if (kind is null or DefinitionKind.Event)
        {
            AddRows(rows, DefinitionKind.Event, snapshot.Definitions.Events.Items, snapshot);
        }

        if (kind is null or DefinitionKind.Spell)
        {
            AddRows(rows, DefinitionKind.Spell, snapshot.Definitions.Spells.Items, snapshot);
        }

        if (kind is null or DefinitionKind.LootTable)
        {
            AddRows(rows, DefinitionKind.LootTable, snapshot.Definitions.LootTables.Items, snapshot);
        }

        if (kind is null or DefinitionKind.Status)
        {
            AddRows(rows, DefinitionKind.Status, snapshot.Definitions.Statuses.Items, snapshot);
        }

        rows.Sort(static (left, right) =>
        {
            var result = left.Kind.CompareTo(right.Kind);
            return result != 0 ? result : left.Id.CompareTo(right.Id);
        });
        return rows;
    }

    /// <summary>Reads one definition as authoring JSON.</summary>
    /// <param name="kind">The definition kind.</param>
    /// <param name="id">The definition identity.</param>
    /// <returns>The authoring JSON object.</returns>
    /// <exception cref="ContentToolException">No definition of that kind and identity exists.</exception>
    public JsonObject ReadDefinition(DefinitionKind kind, Guid id)
    {
        if (!TryGetDefinition(kind, id, out var definition) || definition is null)
        {
            throw NotFound(kind, id);
        }

        return ContentDocumentCodec.WriteDefinition(definition, _effects);
    }

    /// <summary>Adds one definition from authoring JSON fields.</summary>
    /// <param name="kind">The definition kind.</param>
    /// <param name="fields">The authoring fields; an absent <c>id</c> is derived deterministically.</param>
    /// <param name="id">An optional identity to assign or verify.</param>
    /// <returns>The new identity and save outcome.</returns>
    /// <exception cref="ContentToolException">The fields are invalid or the identity already exists.</exception>
    public ContentDefinitionChange AddDefinition(DefinitionKind kind, JsonObject fields, Guid? id = null)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var copy = (JsonObject)fields.DeepClone();
        if (copy["id"] is { } existingNode)
        {
            if (!Guid.TryParse(existingNode.GetValue<string>(), out var existing) || existing == Guid.Empty)
            {
                throw new ContentToolException("content.id.invalid", "The field 'id' must be a non-empty UUID.");
            }

            if (id is { } requested && requested != existing)
            {
                throw new ContentToolException(
                    "content.id.mismatch",
                    FormattableString.Invariant(
                        $"The fields name id '{existing:D}' but the tool call requested '{requested:D}'."));
            }

            id = existing;
        }

        if (id == Guid.Empty)
        {
            throw new ContentToolException("content.id.invalid", "The definition identity must not be empty.");
        }

        if (id is null)
        {
            var seedName = copy["name"]?.GetValue<string>();
            id = ContentToolIds.Derive(FormattableString.Invariant(
                $"{Root}:{kind}:{(string.IsNullOrWhiteSpace(seedName) ? copy.ToJsonString() : seedName)}"));
        }

        var assigned = id.Value;
        copy["id"] = assigned.ToString("D");

        var parsed = ContentDocumentCodec.ParseDefinition(kind, copy, _effects, $"tool/{ContentKinds.NameOf(kind)}.json");
        var edit = AddEdit(kind, parsed);
        var result = ApplyEdits([edit]);
        return new ContentDefinitionChange(assigned, result);
    }

    /// <summary>Changes some fields of one definition from a partial JSON object.</summary>
    /// <param name="kind">The definition kind.</param>
    /// <param name="id">The definition identity.</param>
    /// <param name="changes">The fields to change; null removes an optional field.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The definition is missing or the patched fields are invalid.</exception>
    public ContentEditResult ChangeDefinition(DefinitionKind kind, Guid id, JsonObject changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ContentDocumentCodec.RequireKnownPatch(kind, changes);
        if (changes["id"] is { } idNode)
        {
            if (!Guid.TryParse(idNode.GetValue<string>(), out var changedId) || changedId != id)
            {
                throw new ContentToolException(
                    "content.definition.id-immutable",
                    "Change definition cannot change the identity; delete and create instead.");
            }
        }

        var current = ReadDefinition(kind, id);
        ContentDocumentCodec.ApplyPatch(current, changes);
        current["id"] = id.ToString("D");
        var parsed = ContentDocumentCodec.ParseDefinition(kind, current, _effects, $"tool/{ContentKinds.NameOf(kind)}.json");
        var edit = UpdateEdit(kind, id, parsed);
        return ApplyEdits([edit]);
    }

    /// <summary>Removes one definition from its catalog.</summary>
    /// <param name="kind">The definition kind.</param>
    /// <param name="id">The definition identity.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The definition does not exist.</exception>
    public ContentEditResult DeleteDefinition(DefinitionKind kind, Guid id)
    {
        if (!TryGetDefinition(kind, id, out _))
        {
            throw NotFound(kind, id);
        }

        var edit = RemoveEdit(kind, id);
        return ApplyEdits([edit]);
    }

    private bool TryGetDefinition(DefinitionKind kind, Guid id, out object? definition)
    {
        var definitions = Snapshot.Definitions;
        definition = null;
        if (id == Guid.Empty)
        {
            return false;
        }

        switch (kind)
        {
            case DefinitionKind.Class when definitions.Classes.TryGet(new ContentId<ClassDefinition>(id), out var value):
                definition = value;
                return true;
            case DefinitionKind.Item when definitions.Items.TryGet(new ContentId<ItemDefinition>(id), out var value):
                definition = value;
                return true;
            case DefinitionKind.Npc when definitions.Npcs.TryGet(new ContentId<NpcDefinition>(id), out var value):
                definition = value;
                return true;
            case DefinitionKind.Shop when definitions.Shops.TryGet(new ContentId<ShopDefinition>(id), out var value):
                definition = value;
                return true;
            case DefinitionKind.Tileset when definitions.Tilesets.TryGet(new ContentId<TilesetDefinition>(id), out var value):
                definition = value;
                return true;
            case DefinitionKind.Dialogue
                when definitions.Get<DialogueDefinition>().TryGet(new ContentId<DialogueDefinition>(id), out var value):
                definition = value;
                return true;
            case DefinitionKind.Quest
                when definitions.Get<QuestDefinition>().TryGet(new ContentId<QuestDefinition>(id), out var value):
                definition = value;
                return true;
            case DefinitionKind.Stat when definitions.Stats.TryGet(new ContentId<StatDefinition>(id), out var value):
                definition = value;
                return true;
            case DefinitionKind.Vital when definitions.Vitals.TryGet(new ContentId<VitalDefinition>(id), out var value):
                definition = value;
                return true;
            case DefinitionKind.EquipmentSlot
                when definitions.EquipmentSlots.TryGet(new ContentId<EquipmentSlotDefinition>(id), out var value):
                definition = value;
                return true;
            case DefinitionKind.ItemCategory
                when definitions.ItemCategories.TryGet(new ContentId<ItemCategoryDefinition>(id), out var value):
                definition = value;
                return true;
            case DefinitionKind.DamageType
                when definitions.DamageTypes.TryGet(new ContentId<DamageTypeDefinition>(id), out var value):
                definition = value;
                return true;
            case DefinitionKind.Rarity when definitions.Rarities.TryGet(new ContentId<RarityDefinition>(id), out var value):
                definition = value;
                return true;
            case DefinitionKind.Weather when definitions.Weathers.TryGet(new ContentId<WeatherDefinition>(id), out var value):
                definition = value;
                return true;
            case DefinitionKind.Variable when definitions.Variables.TryGet(new ContentId<VariableDefinition>(id), out var value):
                definition = value;
                return true;
            case DefinitionKind.LootTable when definitions.LootTables.TryGet(new ContentId<LootTableDefinition>(id), out var table):
                definition = table;
                return true;
            case DefinitionKind.VisualEffect when definitions.VisualEffects.TryGet(new ContentId<VisualEffectDefinition>(id), out var visual):
                definition = visual;
                return true;
            case DefinitionKind.Event when definitions.Events.TryGet(new ContentId<EventDefinition>(id), out var value):
                definition = value;
                return true;
            case DefinitionKind.Spell when definitions.Spells.TryGet(new ContentId<SpellDefinition>(id), out var value):
                definition = value;
                return true;
            case DefinitionKind.Status when definitions.Statuses.TryGet(new ContentId<StatusDefinition>(id), out var value):
                definition = value;
                return true;
            default:
                return false;
        }
    }

    private void AddRows<T>(
        List<DefinitionSummary> rows,
        DefinitionKind kind,
        IEnumerable<T> definitions,
        CryBits.Content.Catalogs.ContentSnapshot snapshot)
        where T : Definition<T>
    {
        foreach (var definition in definitions)
        {
            AddRow(rows, kind, definition.Id.Value, definition.Name, definition.Description, snapshot);
        }
    }

    private static void AddRow(
        List<DefinitionSummary> rows,
        DefinitionKind kind,
        Guid id,
        LocalizationKey nameKey,
        LocalizationKey? descriptionKey,
        CryBits.Content.Catalogs.ContentSnapshot snapshot)
    {
        var nameText = nameKey.IsEmpty ? string.Empty : snapshot.Localization.Get(nameKey);
        var descriptionText = descriptionKey is { } key ? snapshot.Localization.Get(key) : null;
        rows.Add(new DefinitionSummary(
            kind,
            id,
            nameKey.Value,
            nameText,
            descriptionKey?.Value,
            descriptionText));
    }

    private static ContentToolException NotFound(DefinitionKind kind, Guid id) =>
        new(
            "content.definition.not-found",
            FormattableString.Invariant(
                $"No {ContentKinds.NameOf(kind)} definition with id '{id:D}' exists. Use list_definitions to see the ids."));

    private static WorkspaceEdit AddEdit(DefinitionKind kind, object definition) =>
        kind switch
        {
            DefinitionKind.Class => new AddDefinitionEdit<ClassDefinition>((ClassDefinition)definition),
            DefinitionKind.Item => new AddDefinitionEdit<ItemDefinition>((ItemDefinition)definition),
            DefinitionKind.Npc => new AddDefinitionEdit<NpcDefinition>((NpcDefinition)definition),
            DefinitionKind.Shop => new AddDefinitionEdit<ShopDefinition>((ShopDefinition)definition),
            DefinitionKind.Tileset => new AddDefinitionEdit<TilesetDefinition>((TilesetDefinition)definition),
            DefinitionKind.Dialogue => new AddDefinitionEdit<DialogueDefinition>((DialogueDefinition)definition),
            DefinitionKind.Quest => new AddDefinitionEdit<QuestDefinition>((QuestDefinition)definition),
            DefinitionKind.Stat => new AddDefinitionEdit<StatDefinition>((StatDefinition)definition),
            DefinitionKind.Vital => new AddDefinitionEdit<VitalDefinition>((VitalDefinition)definition),
            DefinitionKind.EquipmentSlot => new AddDefinitionEdit<EquipmentSlotDefinition>((EquipmentSlotDefinition)definition),
            DefinitionKind.ItemCategory => new AddDefinitionEdit<ItemCategoryDefinition>((ItemCategoryDefinition)definition),
            DefinitionKind.DamageType => new AddDefinitionEdit<DamageTypeDefinition>((DamageTypeDefinition)definition),
            DefinitionKind.Rarity => new AddDefinitionEdit<RarityDefinition>((RarityDefinition)definition),
            DefinitionKind.Weather => new AddDefinitionEdit<WeatherDefinition>((WeatherDefinition)definition),
            DefinitionKind.Variable => new AddDefinitionEdit<VariableDefinition>((VariableDefinition)definition),
            DefinitionKind.Status => new AddDefinitionEdit<StatusDefinition>((StatusDefinition)definition),
            DefinitionKind.Spell => new AddDefinitionEdit<SpellDefinition>((SpellDefinition)definition),
            DefinitionKind.LootTable => new AddDefinitionEdit<LootTableDefinition>((LootTableDefinition)definition),
            DefinitionKind.VisualEffect => new AddDefinitionEdit<VisualEffectDefinition>((VisualEffectDefinition)definition),
            DefinitionKind.Event => new AddDefinitionEdit<EventDefinition>((EventDefinition)definition),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a definition kind."),
        };

    private static WorkspaceEdit UpdateEdit(DefinitionKind kind, Guid id, object definition) =>
        kind switch
        {
            DefinitionKind.Class => new UpdateDefinitionEdit<ClassDefinition>(
                new ContentId<ClassDefinition>(id),
                (ClassDefinition)definition),
            DefinitionKind.Item => new UpdateDefinitionEdit<ItemDefinition>(
                new ContentId<ItemDefinition>(id),
                (ItemDefinition)definition),
            DefinitionKind.Npc => new UpdateDefinitionEdit<NpcDefinition>(
                new ContentId<NpcDefinition>(id),
                (NpcDefinition)definition),
            DefinitionKind.Shop => new UpdateDefinitionEdit<ShopDefinition>(
                new ContentId<ShopDefinition>(id),
                (ShopDefinition)definition),
            DefinitionKind.Tileset => new UpdateDefinitionEdit<TilesetDefinition>(
                new ContentId<TilesetDefinition>(id),
                (TilesetDefinition)definition),
            DefinitionKind.Dialogue => new UpdateDefinitionEdit<DialogueDefinition>(
                new ContentId<DialogueDefinition>(id),
                (DialogueDefinition)definition),
            DefinitionKind.Quest => new UpdateDefinitionEdit<QuestDefinition>(
                new ContentId<QuestDefinition>(id),
                (QuestDefinition)definition),
            DefinitionKind.Stat => new UpdateDefinitionEdit<StatDefinition>(
                new ContentId<StatDefinition>(id),
                (StatDefinition)definition),
            DefinitionKind.Vital => new UpdateDefinitionEdit<VitalDefinition>(
                new ContentId<VitalDefinition>(id),
                (VitalDefinition)definition),
            DefinitionKind.EquipmentSlot => new UpdateDefinitionEdit<EquipmentSlotDefinition>(
                new ContentId<EquipmentSlotDefinition>(id),
                (EquipmentSlotDefinition)definition),
            DefinitionKind.ItemCategory => new UpdateDefinitionEdit<ItemCategoryDefinition>(
                new ContentId<ItemCategoryDefinition>(id),
                (ItemCategoryDefinition)definition),
            DefinitionKind.DamageType => new UpdateDefinitionEdit<DamageTypeDefinition>(
                new ContentId<DamageTypeDefinition>(id),
                (DamageTypeDefinition)definition),
            DefinitionKind.Rarity => new UpdateDefinitionEdit<RarityDefinition>(
                new ContentId<RarityDefinition>(id),
                (RarityDefinition)definition),
            DefinitionKind.Weather => new UpdateDefinitionEdit<WeatherDefinition>(
                new ContentId<WeatherDefinition>(id),
                (WeatherDefinition)definition),
            DefinitionKind.Variable => new UpdateDefinitionEdit<VariableDefinition>(
                new ContentId<VariableDefinition>(id),
                (VariableDefinition)definition),
            DefinitionKind.LootTable => new UpdateDefinitionEdit<LootTableDefinition>(
                new ContentId<LootTableDefinition>(id),
                (LootTableDefinition)definition),
            DefinitionKind.VisualEffect => new UpdateDefinitionEdit<VisualEffectDefinition>(
                new ContentId<VisualEffectDefinition>(id),
                (VisualEffectDefinition)definition),
            DefinitionKind.Event => new UpdateDefinitionEdit<EventDefinition>(
                new ContentId<EventDefinition>(id),
                (EventDefinition)definition),
            DefinitionKind.Spell => new UpdateDefinitionEdit<SpellDefinition>(
                new ContentId<SpellDefinition>(id),
                (SpellDefinition)definition),
            DefinitionKind.Status => new UpdateDefinitionEdit<StatusDefinition>(
                new ContentId<StatusDefinition>(id),
                (StatusDefinition)definition),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a definition kind."),
        };

    private static WorkspaceEdit RemoveEdit(DefinitionKind kind, Guid id) =>
        kind switch
        {
            DefinitionKind.Class => new RemoveDefinitionEdit<ClassDefinition>(new ContentId<ClassDefinition>(id)),
            DefinitionKind.Item => new RemoveDefinitionEdit<ItemDefinition>(new ContentId<ItemDefinition>(id)),
            DefinitionKind.Npc => new RemoveDefinitionEdit<NpcDefinition>(new ContentId<NpcDefinition>(id)),
            DefinitionKind.Shop => new RemoveDefinitionEdit<ShopDefinition>(new ContentId<ShopDefinition>(id)),
            DefinitionKind.Tileset => new RemoveDefinitionEdit<TilesetDefinition>(new ContentId<TilesetDefinition>(id)),
            DefinitionKind.Dialogue => new RemoveDefinitionEdit<DialogueDefinition>(new ContentId<DialogueDefinition>(id)),
            DefinitionKind.Quest => new RemoveDefinitionEdit<QuestDefinition>(new ContentId<QuestDefinition>(id)),
            DefinitionKind.Stat => new RemoveDefinitionEdit<StatDefinition>(new ContentId<StatDefinition>(id)),
            DefinitionKind.Vital => new RemoveDefinitionEdit<VitalDefinition>(new ContentId<VitalDefinition>(id)),
            DefinitionKind.EquipmentSlot => new RemoveDefinitionEdit<EquipmentSlotDefinition>(new ContentId<EquipmentSlotDefinition>(id)),
            DefinitionKind.ItemCategory => new RemoveDefinitionEdit<ItemCategoryDefinition>(new ContentId<ItemCategoryDefinition>(id)),
            DefinitionKind.DamageType => new RemoveDefinitionEdit<DamageTypeDefinition>(new ContentId<DamageTypeDefinition>(id)),
            DefinitionKind.Rarity => new RemoveDefinitionEdit<RarityDefinition>(new ContentId<RarityDefinition>(id)),
            DefinitionKind.Weather => new RemoveDefinitionEdit<WeatherDefinition>(new ContentId<WeatherDefinition>(id)),
            DefinitionKind.Variable => new RemoveDefinitionEdit<VariableDefinition>(new ContentId<VariableDefinition>(id)),
            DefinitionKind.Status => new RemoveDefinitionEdit<StatusDefinition>(new ContentId<StatusDefinition>(id)),
            DefinitionKind.Spell => new RemoveDefinitionEdit<SpellDefinition>(new ContentId<SpellDefinition>(id)),
            DefinitionKind.LootTable => new RemoveDefinitionEdit<LootTableDefinition>(new ContentId<LootTableDefinition>(id)),
            DefinitionKind.VisualEffect => new RemoveDefinitionEdit<VisualEffectDefinition>(new ContentId<VisualEffectDefinition>(id)),
            DefinitionKind.Event => new RemoveDefinitionEdit<EventDefinition>(new ContentId<EventDefinition>(id)),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a definition kind."),
        };
}
