using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Results;
using CryBits.Persistence.Models;
using System.Collections.Immutable;
using System.Text.Json;

namespace CryBits.Persistence.EntityFrameworkCore.Json;

/// <summary>
/// Converts between <see cref="CharacterState"/> and the versioned durable JSON document.
/// </summary>
/// <remarks>
/// <para>
/// The document version is <see cref="CharacterState.CurrentSchemaVersion"/>. A document from a newer
/// schema is rejected because it cannot be read safely; a version 1 document is migrated to version 2
/// with an empty quest log. Serialization is source-generated: no reflection serializer runs at runtime.
/// </para>
/// <para>
/// Enums are pinned to their stable names, so inserting a value in the middle of an engine enum never
/// rewrites a stored character.
/// </para>
/// </remarks>
public static class CharacterStateJson
{
    /// <summary>The media type of a stored character document.</summary>
    public const string MediaType = "application/vnd.crybits.character-state+json";

    /// <summary>Serializes a durable character document.</summary>
    /// <param name="state">The document to serialize.</param>
    /// <returns>The compact JSON text stored by the provider.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// A legacy document carries data its version cannot represent: quest entries in version 1, a look
    /// before version 3, or module sections before version 4.
    /// </exception>
    public static string Serialize(CharacterState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (state.SchemaVersion < 3 && state.LookId is not null)
        {
            throw new InvalidOperationException(
                "A character document older than schema version 3 cannot store a look.");
        }

        if (state.SchemaVersion < 4 && !state.Sections.IsEmpty)
        {
            throw new InvalidOperationException(
                "A character document older than schema version 4 cannot store module sections.");
        }

        if (state.SchemaVersion < 5 && !state.CustomVitals.IsEmpty)
        {
            throw new InvalidOperationException(
                "A character document older than schema version 5 cannot store custom vital pools.");
        }

        if (state.SchemaVersion == 1)
        {
            if (!state.Quests.IsEmpty)
            {
                throw new InvalidOperationException(
                    "A schema version 1 character document cannot store quest entries.");
            }

            var legacy = new CharacterStateDocumentV1(
                state.SchemaVersion,
                state.Zone.Value,
                state.Map.Value,
                state.Tile.X,
                state.Tile.Y,
                state.World.X,
                state.World.Y,
                state.Facing.ToString(),
                state.ClassId.Value,
                state.DisplayName,
                state.Level,
                state.Experience,
                state.StatPoints,
                ToStatDocument(state.AllocatedStats),
                ToVitalsDocument(state.Vitals),
                [.. state.Inventory.Select(slot => new InventorySlotDocument(slot.Slot, slot.Item.Value, slot.Amount))],
                [.. state.Equipment.Select(slot => new EquipmentSlotDocument(slot.Slot.ToString(), slot.Item.Value))],
                [.. state.Hotbar.Select(slot => new HotbarSlotDocument(slot.Slot, slot.Item.Value, slot.IsSpell))],
                state.PartyId,
                state.PlayedTicks,
                state.LastSeenAt);

            return JsonSerializer.Serialize(legacy, CharacterStateJsonContext.Default.CharacterStateDocumentV1);
        }

        if (state.SchemaVersion == 2)
        {
            var legacyV2 = new CharacterStateDocumentV2(
                state.SchemaVersion,
                state.Zone.Value,
                state.Map.Value,
                state.Tile.X,
                state.Tile.Y,
                state.World.X,
                state.World.Y,
                state.Facing.ToString(),
                state.ClassId.Value,
                state.DisplayName,
                state.Level,
                state.Experience,
                state.StatPoints,
                ToStatDocument(state.AllocatedStats),
                ToVitalsDocument(state.Vitals),
                [.. state.Inventory.Select(slot => new InventorySlotDocument(slot.Slot, slot.Item.Value, slot.Amount))],
                [.. state.Equipment.Select(slot => new EquipmentSlotDocument(slot.Slot.ToString(), slot.Item.Value))],
                [.. state.Hotbar.Select(slot => new HotbarSlotDocument(slot.Slot, slot.Item.Value, slot.IsSpell))],
                [.. state.Quests.Select(slot => new QuestSlotDocument(
                    slot.Slot,
                    slot.Quest.Value,
                    slot.Kills0,
                    slot.Kills1,
                    slot.Kills2,
                    slot.Kills3,
                    slot.Done))],
                state.PartyId,
                state.PlayedTicks,
                state.LastSeenAt);

            return JsonSerializer.Serialize(legacyV2, CharacterStateJsonContext.Default.CharacterStateDocumentV2);
        }

        if (state.SchemaVersion == 3)
        {
            var legacyV3 = new CharacterStateDocumentV3(
                state.SchemaVersion,
                state.Zone.Value,
                state.Map.Value,
                state.Tile.X,
                state.Tile.Y,
                state.World.X,
                state.World.Y,
                state.Facing.ToString(),
                state.ClassId.Value,
                state.DisplayName,
                state.Level,
                state.Experience,
                state.StatPoints,
                ToStatDocument(state.AllocatedStats),
                ToVitalsDocument(state.Vitals),
                [.. state.Inventory.Select(slot => new InventorySlotDocument(slot.Slot, slot.Item.Value, slot.Amount))],
                [.. state.Equipment.Select(slot => new EquipmentSlotDocument(slot.Slot.ToString(), slot.Item.Value))],
                [.. state.Hotbar.Select(slot => new HotbarSlotDocument(slot.Slot, slot.Item.Value, slot.IsSpell))],
                [.. state.Quests.Select(slot => new QuestSlotDocument(
                    slot.Slot,
                    slot.Quest.Value,
                    slot.Kills0,
                    slot.Kills1,
                    slot.Kills2,
                    slot.Kills3,
                    slot.Done))],
                state.PartyId,
                state.PlayedTicks,
                state.LastSeenAt,
                state.LookId);

            return JsonSerializer.Serialize(legacyV3, CharacterStateJsonContext.Default.CharacterStateDocumentV3);
        }

        if (state.SchemaVersion == 4)
        {
            var legacyV4 = new CharacterStateDocumentV4(
                state.SchemaVersion,
                state.Zone.Value,
                state.Map.Value,
                state.Tile.X,
                state.Tile.Y,
                state.World.X,
                state.World.Y,
                state.Facing.ToString(),
                state.ClassId.Value,
                state.DisplayName,
                state.Level,
                state.Experience,
                state.StatPoints,
                ToStatDocument(state.AllocatedStats),
                ToVitalsDocument(state.Vitals),
                [.. state.Inventory.Select(slot => new InventorySlotDocument(slot.Slot, slot.Item.Value, slot.Amount))],
                [.. state.Equipment.Select(slot => new EquipmentSlotDocument(slot.Slot.ToString(), slot.Item.Value))],
                [.. state.Hotbar.Select(slot => new HotbarSlotDocument(slot.Slot, slot.Item.Value, slot.IsSpell))],
                [.. state.Quests.Select(slot => new QuestSlotDocument(
                    slot.Slot,
                    slot.Quest.Value,
                    slot.Kills0,
                    slot.Kills1,
                    slot.Kills2,
                    slot.Kills3,
                    slot.Done))],
                state.PartyId,
                state.PlayedTicks,
                state.LastSeenAt,
                state.LookId,
                [.. state.Sections.Select(section => new ModuleSectionDocument(
                    section.Name,
                    section.Version,
                    section.Data))],
                [.. state.Stats.Select(stat => new NamedStatDocument(stat.Key, stat.Value))],
                [.. state.CustomEquipment.Select(slot => new CustomEquipmentSlotDocument(slot.SlotKey, slot.Copy, slot.Item.Value))]);

            return JsonSerializer.Serialize(legacyV4, CharacterStateJsonContext.Default.CharacterStateDocumentV4);
        }

        var document = new CharacterStateDocumentV5(
            state.SchemaVersion,
            state.Zone.Value,
            state.Map.Value,
            state.Tile.X,
            state.Tile.Y,
            state.World.X,
            state.World.Y,
            state.Facing.ToString(),
            state.ClassId.Value,
            state.DisplayName,
            state.Level,
            state.Experience,
            state.StatPoints,
            ToStatDocument(state.AllocatedStats),
            ToVitalsDocument(state.Vitals),
            [.. state.Inventory.Select(slot => new InventorySlotDocument(slot.Slot, slot.Item.Value, slot.Amount))],
            [.. state.Equipment.Select(slot => new EquipmentSlotDocument(slot.Slot.ToString(), slot.Item.Value))],
            [.. state.Hotbar.Select(slot => new HotbarSlotDocument(slot.Slot, slot.Item.Value, slot.IsSpell))],
            [.. state.Quests.Select(slot => new QuestSlotDocument(
                slot.Slot,
                slot.Quest.Value,
                slot.Kills0,
                slot.Kills1,
                slot.Kills2,
                slot.Kills3,
                slot.Done))],
            state.PartyId,
            state.PlayedTicks,
            state.LastSeenAt,
            state.LookId,
            [.. state.Sections.Select(section => new ModuleSectionDocument(
                section.Name,
                section.Version,
                section.Data))],
            [.. state.Stats.Select(stat => new NamedStatDocument(stat.Key, stat.Value))],
            [.. state.CustomEquipment.Select(slot => new CustomEquipmentSlotDocument(slot.SlotKey, slot.Copy, slot.Item.Value))],
            [.. state.CustomVitals.Select(vital => new NamedVitalDocument(vital.Key, vital.Value))],
            state.ActiveStatuses.IsEmpty
                ? null
                : [.. state.ActiveStatuses.Select(s => new ActiveStatusDocument(s.Key, s.Caster.Value, s.RemainingTicks, s.ShieldRemaining, s.Stacks, s.CountsOffline))],
            state.Spells.IsEmpty
                ? null
                : [.. state.Spells.Select(spell => new SpellDocument(spell.SpellId, spell.CooldownTicks))]);

        return JsonSerializer.Serialize(document, CharacterStateJsonContext.Default.CharacterStateDocumentV5);
    }

    /// <summary>Reads a durable character document.</summary>
    /// <param name="json">The stored JSON text.</param>
    /// <returns>
    /// The document, or <c>persistence.invalid_state</c> when the text is not a readable document, uses
    /// an unknown enum name, or carries a schema version this build cannot read.
    /// </returns>
    /// <remarks>
    /// A version 1 document is migrated to the current schema version with an empty quest log, a version
    /// 2 document with an empty quest log kept, and a version 3 document with no look, so a character
    /// saved before a feature existed loads without losing any state. Every document migrates to version
    /// 4 with empty module sections.
    /// </remarks>
    public static Result<CharacterState> TryDeserialize(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Result<CharacterState>.Fail(
                PersistenceErrors.InvalidStateError("The stored character document is empty."));
        }

        if (!TryReadSchemaVersion(json, out var schemaVersion))
        {
            return Result<CharacterState>.Fail(
                PersistenceErrors.InvalidStateError(
                    "The stored character document is not valid JSON or does not record a schema version."));
        }

        if (schemaVersion is < 1 or > CharacterState.CurrentSchemaVersion)
        {
            return Result<CharacterState>.Fail(
                PersistenceErrors.InvalidStateError(
                    $"The stored character document schema version {schemaVersion} is not supported by this build (1..{CharacterState.CurrentSchemaVersion})."));
        }

        return schemaVersion switch
        {
            1 => DeserializeV1(json),
            2 => DeserializeV2(json),
            3 => DeserializeV3(json),
            4 => DeserializeV4(json),
            _ => DeserializeV5(json),
        };
    }

    /// <summary>Reads the schema version recorded by a stored document.</summary>
    /// <param name="json">The stored JSON text.</param>
    /// <param name="schemaVersion">The recorded schema version.</param>
    /// <returns><see langword="true"/> when the document is a JSON object with an integer schema version.</returns>
    internal static bool TryReadSchemaVersion(string json, out int schemaVersion)
    {
        schemaVersion = 0;
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("schemaVersion", out var version)
                && version.TryGetInt32(out schemaVersion);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static Result<CharacterState> DeserializeV1(string json)
    {
        CharacterStateDocumentV1? document;
        try
        {
            document = JsonSerializer.Deserialize(
                json,
                CharacterStateJsonContext.Default.CharacterStateDocumentV1);
        }
        catch (JsonException exception)
        {
            return InvalidJson(exception);
        }

        if (document is null)
        {
            return MissingDocument();
        }

        if (document.AllocatedStats is null)
        {
            return MissingDocumentPart("allocatedStats");
        }

        if (document.Vitals is null)
        {
            return MissingDocumentPart("vitals");
        }

        if (!ValidateDocumentParts(document.Facing, document.AllocatedStats, document.Vitals, out var facing))
        {
            return Result<CharacterState>.Fail(
                PersistenceErrors.InvalidStateError("The stored character document is invalid."));
        }

        return MapState(
            CharacterState.CurrentSchemaVersion,
            document.Zone,
            document.Map,
            document.TileX,
            document.TileY,
            document.WorldX,
            document.WorldY,
            facing,
            document.ClassId,
            document.DisplayName,
            document.Level,
            document.Experience,
            document.StatPoints,
            document.AllocatedStats,
            document.Vitals,
            document.Inventory,
            document.Equipment,
            document.Hotbar,
            [],
            document.PartyId,
            document.PlayedTicks,
            document.LastSeenAt,
            null,
            null,
            null,
            null,
            null);
    }

    private static Result<CharacterState> DeserializeV2(string json)
    {
        CharacterStateDocumentV2? document;
        try
        {
            document = JsonSerializer.Deserialize(
                json,
                CharacterStateJsonContext.Default.CharacterStateDocumentV2);
        }
        catch (JsonException exception)
        {
            return InvalidJson(exception);
        }

        if (document is null)
        {
            return MissingDocument();
        }

        if (document.AllocatedStats is null)
        {
            return MissingDocumentPart("allocatedStats");
        }

        if (document.Vitals is null)
        {
            return MissingDocumentPart("vitals");
        }

        if (document.Quests is null)
        {
            return MissingDocumentPart("quests");
        }

        if (document.Quests.Any(static quest => quest is null))
        {
            return NullDocumentEntry(nameof(CharacterState.Quests));
        }

        if (!ValidateDocumentParts(document.Facing, document.AllocatedStats, document.Vitals, out var facing))
        {
            return Result<CharacterState>.Fail(
                PersistenceErrors.InvalidStateError("The stored character document is invalid."));
        }

        return MapState(
            CharacterState.CurrentSchemaVersion,
            document.Zone,
            document.Map,
            document.TileX,
            document.TileY,
            document.WorldX,
            document.WorldY,
            facing,
            document.ClassId,
            document.DisplayName,
            document.Level,
            document.Experience,
            document.StatPoints,
            document.AllocatedStats,
            document.Vitals,
            document.Inventory,
            document.Equipment,
            document.Hotbar,
            document.Quests,
            document.PartyId,
            document.PlayedTicks,
            document.LastSeenAt,
            null,
            null,
            null,
            null,
            null);
    }

    private static Result<CharacterState> DeserializeV3(string json)
    {
        CharacterStateDocumentV3? document;
        try
        {
            document = JsonSerializer.Deserialize(
                json,
                CharacterStateJsonContext.Default.CharacterStateDocumentV3);
        }
        catch (JsonException exception)
        {
            return InvalidJson(exception);
        }

        if (document is null)
        {
            return MissingDocument();
        }

        if (document.AllocatedStats is null)
        {
            return MissingDocumentPart("allocatedStats");
        }

        if (document.Vitals is null)
        {
            return MissingDocumentPart("vitals");
        }

        if (document.Quests is null)
        {
            return MissingDocumentPart("quests");
        }

        if (document.Quests.Any(static quest => quest is null))
        {
            return NullDocumentEntry(nameof(CharacterState.Quests));
        }

        if (!ValidateDocumentParts(document.Facing, document.AllocatedStats, document.Vitals, out var facing))
        {
            return Result<CharacterState>.Fail(
                PersistenceErrors.InvalidStateError("The stored character document is invalid."));
        }

        return MapState(
            CharacterState.CurrentSchemaVersion,
            document.Zone,
            document.Map,
            document.TileX,
            document.TileY,
            document.WorldX,
            document.WorldY,
            facing,
            document.ClassId,
            document.DisplayName,
            document.Level,
            document.Experience,
            document.StatPoints,
            document.AllocatedStats,
            document.Vitals,
            document.Inventory,
            document.Equipment,
            document.Hotbar,
            document.Quests,
            document.PartyId,
            document.PlayedTicks,
            document.LastSeenAt,
            document.LookId,
            null,
            null,
            null,
            null);
    }

    private static Result<CharacterState> DeserializeV4(string json)
    {
        CharacterStateDocumentV4? document;
        try
        {
            document = JsonSerializer.Deserialize(
                json,
                CharacterStateJsonContext.Default.CharacterStateDocumentV4);
        }
        catch (JsonException exception)
        {
            return InvalidJson(exception);
        }

        if (document is null)
        {
            return MissingDocument();
        }

        if (document.AllocatedStats is null)
        {
            return MissingDocumentPart("allocatedStats");
        }

        if (document.Vitals is null)
        {
            return MissingDocumentPart("vitals");
        }

        if (document.Quests is null)
        {
            return MissingDocumentPart("quests");
        }

        if (document.Quests.Any(static quest => quest is null))
        {
            return NullDocumentEntry(nameof(CharacterState.Quests));
        }

        if (document.Sections is null)
        {
            return MissingDocumentPart("sections");
        }

        if (document.Sections.Any(static section => section is null))
        {
            return NullDocumentEntry(nameof(CharacterState.Sections));
        }

        if (!ValidateDocumentParts(document.Facing, document.AllocatedStats, document.Vitals, out var facing))
        {
            return Result<CharacterState>.Fail(
                PersistenceErrors.InvalidStateError("The stored character document is invalid."));
        }

        return MapState(
            CharacterState.CurrentSchemaVersion,
            document.Zone,
            document.Map,
            document.TileX,
            document.TileY,
            document.WorldX,
            document.WorldY,
            facing,
            document.ClassId,
            document.DisplayName,
            document.Level,
            document.Experience,
            document.StatPoints,
            document.AllocatedStats,
            document.Vitals,
            document.Inventory,
            document.Equipment,
            document.Hotbar,
            document.Quests,
            document.PartyId,
            document.PlayedTicks,
            document.LastSeenAt,
            document.LookId,
            document.Sections,
            document.Stats,
            document.CustomEquipment,
            null);
    }

    private static Result<CharacterState> DeserializeV5(string json)
    {
        CharacterStateDocumentV5? document;
        try
        {
            document = JsonSerializer.Deserialize(
                json,
                CharacterStateJsonContext.Default.CharacterStateDocumentV5);
        }
        catch (JsonException exception)
        {
            return InvalidJson(exception);
        }

        if (document is null)
        {
            return MissingDocument();
        }

        if (document.AllocatedStats is null)
        {
            return MissingDocumentPart("allocatedStats");
        }

        if (document.Vitals is null)
        {
            return MissingDocumentPart("vitals");
        }

        if (document.Quests is null)
        {
            return MissingDocumentPart("quests");
        }

        if (document.Quests.Any(static quest => quest is null))
        {
            return NullDocumentEntry(nameof(CharacterState.Quests));
        }

        if (document.Sections is null)
        {
            return MissingDocumentPart("sections");
        }

        if (document.Sections.Any(static section => section is null))
        {
            return NullDocumentEntry(nameof(CharacterState.Sections));
        }

        if (document.CustomVitals is { } vitals && vitals.Any(static vital => vital is null))
        {
            return NullDocumentEntry(nameof(CharacterState.CustomVitals));
        }

        if (!ValidateDocumentParts(document.Facing, document.AllocatedStats, document.Vitals, out var facing))
        {
            return Result<CharacterState>.Fail(
                PersistenceErrors.InvalidStateError("The stored character document is invalid."));
        }

        return MapState(
            CharacterState.CurrentSchemaVersion,
            document.Zone,
            document.Map,
            document.TileX,
            document.TileY,
            document.WorldX,
            document.WorldY,
            facing,
            document.ClassId,
            document.DisplayName,
            document.Level,
            document.Experience,
            document.StatPoints,
            document.AllocatedStats,
            document.Vitals,
            document.Inventory,
            document.Equipment,
            document.Hotbar,
            document.Quests,
            document.PartyId,
            document.PlayedTicks,
            document.LastSeenAt,
            document.LookId,
            document.Sections,
            document.Stats,
            document.CustomEquipment,
            document.CustomVitals,
            document.ActiveStatuses,
            document.Spells);
    }

    private static bool ValidateDocumentParts(
        string? facingName,
        StatDocument? allocatedStats,
        VitalsDocument? vitals,
        out Direction facing)
    {
        facing = default;
        return TryParseEnum(facingName, out facing)
            && allocatedStats is not null
            && vitals is not null;
    }

    private static Result<CharacterState> MapState(
        int schemaVersion,
        Guid zone,
        Guid map,
        int tileX,
        int tileY,
        int worldX,
        int worldY,
        Direction facing,
        Guid classId,
        string displayName,
        int level,
        long experience,
        int statPoints,
        StatDocument allocatedStats,
        VitalsDocument vitals,
        InventorySlotDocument[]? inventorySlots,
        EquipmentSlotDocument[]? equipmentSlots,
        HotbarSlotDocument[]? hotbarSlots,
        QuestSlotDocument[]? questSlots,
        Guid? partyId,
        long playedTicks,
        DateTimeOffset lastSeenAt,
        Guid? lookId,
        ModuleSectionDocument[]? sections,
        NamedStatDocument[]? stats,
        CustomEquipmentSlotDocument[]? customEquipment,
        NamedVitalDocument[]? customVitals,
        ActiveStatusDocument[]? activeStatuses = null,
        SpellDocument[]? spells = null)
    {
        var equipment = ImmutableArray.CreateBuilder<EquipmentSlotState>(equipmentSlots?.Length ?? 0);
        foreach (var slot in equipmentSlots ?? [])
        {
            if (slot is null || !TryParseEnum(slot.Slot, out EquipmentSlot position))
            {
                return InvalidEnum(nameof(CharacterState.Equipment), slot?.Slot ?? "<null>");
            }

            equipment.Add(new EquipmentSlotState(position, new ContentId<ItemDefinition>(slot.Item)));
        }

        var inventory = ImmutableArray.CreateBuilder<InventorySlotState>(inventorySlots?.Length ?? 0);
        foreach (var slot in inventorySlots ?? [])
        {
            if (slot is null)
            {
                return NullDocumentEntry(nameof(CharacterState.Inventory));
            }

            inventory.Add(new InventorySlotState(
                slot.Slot,
                new ContentId<ItemDefinition>(slot.Item),
                slot.Amount));
        }

        var hotbar = ImmutableArray.CreateBuilder<HotbarSlotState>(hotbarSlots?.Length ?? 0);
        foreach (var slot in hotbarSlots ?? [])
        {
            if (slot is null)
            {
                return NullDocumentEntry(nameof(CharacterState.Hotbar));
            }

            hotbar.Add(new HotbarSlotState(slot.Slot, new ContentId<ItemDefinition>(slot.Item), slot.Spell));
        }

        var quests = ImmutableArray.CreateBuilder<QuestSlotState>(questSlots?.Length ?? 0);
        foreach (var slot in questSlots ?? [])
        {
            if (slot is null)
            {
                return NullDocumentEntry(nameof(CharacterState.Quests));
            }

            quests.Add(new QuestSlotState(
                slot.Slot,
                new ContentId<QuestDefinition>(slot.Quest),
                slot.Kills0,
                slot.Kills1,
                slot.Kills2,
                slot.Kills3,
                slot.Done));
        }

        var moduleSections = ImmutableArray.CreateBuilder<ModuleSaveSection>(sections?.Length ?? 0);
        foreach (var section in sections ?? [])
        {
            moduleSections.Add(new ModuleSaveSection(section.Name, section.Version, section.Data));
        }

        var namedStats = ImmutableArray.CreateBuilder<StatValueState>(stats?.Length ?? 0);
        foreach (var stat in stats ?? [])
        {
            if (stat is null)
            {
                return NullDocumentEntry(nameof(CharacterState.Stats));
            }

            namedStats.Add(new StatValueState(stat.Key, stat.Value));
        }

        var namedVitals = ImmutableArray.CreateBuilder<CustomVitalState>(customVitals?.Length ?? 0);
        foreach (var vital in customVitals ?? [])
        {
            if (vital is null)
            {
                return NullDocumentEntry(nameof(CharacterState.CustomVitals));
            }

            namedVitals.Add(new CustomVitalState(vital.Key, vital.Value));
        }

        var savedStatuses = ImmutableArray.CreateBuilder<ActiveStatusState>(activeStatuses?.Length ?? 0);
        foreach (var st in activeStatuses ?? [])
        {
            if (st is null || string.IsNullOrWhiteSpace(st.Key) || st.Stacks == 0)
            {
                continue;
            }

            savedStatuses.Add(new ActiveStatusState(
                st.Key,
                new EntityKey(st.Caster),
                Math.Max(0L, st.RemainingTicks),
                Math.Max(0, st.ShieldRemaining),
                (byte)Math.Min(st.Stacks, (byte)StatusDefinition.MaxAllowedStacks),
                st.CountsOffline));
        }

        var savedSpells = ImmutableArray.CreateBuilder<SpellState>(spells?.Length ?? 0);
        foreach (var spell in spells ?? [])
        {
            if (spell is null || spell.Spell == Guid.Empty)
            {
                return NullDocumentEntry(nameof(CharacterState.Spells));
            }

            savedSpells.Add(new SpellState(spell.Spell, Math.Max(0L, spell.CooldownTicks)));
        }

        var customSlots = ImmutableArray.CreateBuilder<CustomEquipmentSlotState>(customEquipment?.Length ?? 0);
        foreach (var slot in customEquipment ?? [])
        {
            if (slot is null)
            {
                return NullDocumentEntry(nameof(CharacterState.CustomEquipment));
            }

            customSlots.Add(new CustomEquipmentSlotState(
                slot.SlotKey,
                slot.Copy,
                new ContentId<ItemDefinition>(slot.Item)));
        }

        try
        {
            return Result<CharacterState>.Ok(
                new CharacterState(
                    schemaVersion,
                    new ZoneId(zone),
                    new MapId(map),
                    new TilePosition(tileX, tileY),
                    new WorldPosition(worldX, worldY),
                    facing,
                    new ContentId<ClassDefinition>(classId),
                    displayName,
                    level,
                    experience,
                    statPoints,
                    new StatBlock(
                        allocatedStats.Strength,
                        allocatedStats.Endurance,
                        allocatedStats.Intelligence,
                        allocatedStats.Agility,
                        allocatedStats.Will),
                    new Vitals(
                        vitals.Hp,
                        vitals.Mp,
                        vitals.MaxHp,
                        vitals.MaxMp),
                    inventory.ToImmutable(),
                    equipment.ToImmutable(),
                    hotbar.ToImmutable(),
                    quests.ToImmutable(),
                    partyId,
                    playedTicks,
                    lastSeenAt,
                    lookId,
                    moduleSections.ToImmutable(),
                    namedStats.ToImmutable(),
                    customSlots.ToImmutable(),
                    namedVitals.ToImmutable(),
                    savedStatuses.ToImmutable(),
                    savedSpells.ToImmutable()));
        }
        catch (ArgumentException exception)
        {
            return Result<CharacterState>.Fail(
                PersistenceErrors.InvalidStateError(
                    $"The stored character document violates a durable invariant: {exception.Message}"));
        }
    }

    private static StatDocument ToStatDocument(StatBlock stats) =>
        new(stats.Strength, stats.Endurance, stats.Intelligence, stats.Agility, stats.Will);

    private static VitalsDocument ToVitalsDocument(Vitals vitals) =>
        new(vitals.Hp, vitals.Mp, vitals.MaxHp, vitals.MaxMp);

    private static bool TryParseEnum<TEnum>(string? text, out TEnum value)
        where TEnum : struct, Enum =>
        Enum.TryParse(text, ignoreCase: false, out value) && Enum.IsDefined(value);

    private static Result<CharacterState> InvalidJson(JsonException exception) =>
        Result<CharacterState>.Fail(
            PersistenceErrors.InvalidStateError(
                $"The stored character document is not valid JSON: {exception.Message}"));

    private static Result<CharacterState> MissingDocument() =>
        Result<CharacterState>.Fail(
            PersistenceErrors.InvalidStateError("The stored character document is missing."));

    private static Result<CharacterState> InvalidEnum(string field, string text) =>
        Result<CharacterState>.Fail(
            PersistenceErrors.InvalidStateError(
                $"The stored character document has an unknown {field} value '{text}'."));

    private static Result<CharacterState> MissingDocumentPart(string field) =>
        Result<CharacterState>.Fail(
            PersistenceErrors.InvalidStateError(
                $"The stored character document is missing the '{field}' object."));

    private static Result<CharacterState> NullDocumentEntry(string field) =>
        Result<CharacterState>.Fail(
            PersistenceErrors.InvalidStateError(
                $"The stored character document contains a null '{field}' entry."));
}
