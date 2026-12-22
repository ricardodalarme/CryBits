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
/// schema is rejected because it cannot be read safely; an older one is accepted so a future migration
/// can map it. Serialization is source-generated: no reflection serializer runs at runtime.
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
    public static string Serialize(CharacterState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var document = new CharacterStateDocumentV1(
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
            new StatDocument(
                state.AllocatedStats.Strength,
                state.AllocatedStats.Endurance,
                state.AllocatedStats.Intelligence,
                state.AllocatedStats.Agility,
                state.AllocatedStats.Will),
            new VitalsDocument(
                state.Vitals.Hp,
                state.Vitals.Mp,
                state.Vitals.MaxHp,
                state.Vitals.MaxMp),
            [.. state.Inventory.Select(slot => new InventorySlotDocument(slot.Slot, slot.Item.Value, slot.Amount))],
            [.. state.Equipment.Select(slot => new EquipmentSlotDocument(slot.Slot.ToString(), slot.Item.Value))],
            [.. state.Hotbar.Select(slot => new HotbarSlotDocument(slot.Slot, slot.Item.Value))],
            state.PartyId,
            state.PlayedTicks,
            state.LastSeenAt);

        return JsonSerializer.Serialize(document, CharacterStateJsonContext.Default.CharacterStateDocumentV1);
    }

    /// <summary>Reads a durable character document.</summary>
    /// <param name="json">The stored JSON text.</param>
    /// <returns>
    /// The document, or <c>persistence.invalid_state</c> when the text is not a readable document, uses
    /// an unknown enum name, or carries a schema version this build cannot read.
    /// </returns>
    public static Result<CharacterState> TryDeserialize(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Result<CharacterState>.Fail(
                PersistenceErrors.InvalidStateError("The stored character document is empty."));
        }

        CharacterStateDocumentV1? document;
        try
        {
            document = JsonSerializer.Deserialize(
                json,
                CharacterStateJsonContext.Default.CharacterStateDocumentV1);
        }
        catch (JsonException exception)
        {
            return Result<CharacterState>.Fail(
                PersistenceErrors.InvalidStateError(
                    $"The stored character document is not valid JSON: {exception.Message}"));
        }

        if (document is null)
        {
            return Result<CharacterState>.Fail(
                PersistenceErrors.InvalidStateError("The stored character document is missing."));
        }

        if (document.SchemaVersion is < 1 or > CharacterState.CurrentSchemaVersion)
        {
            return Result<CharacterState>.Fail(
                PersistenceErrors.InvalidStateError(
                    $"The stored character document schema version {document.SchemaVersion} is not supported by this build (1..{CharacterState.CurrentSchemaVersion})."));
        }

        if (!TryParseEnum(document.Facing, out Direction facing))
        {
            return InvalidEnum(nameof(CharacterState.Facing), document.Facing);
        }

        // A truncated or hand-edited document can omit a nested object; report it as invalid state
        // instead of letting a null dereference escape the provider.
        if (document.AllocatedStats is null)
        {
            return MissingDocumentPart("allocatedStats");
        }

        if (document.Vitals is null)
        {
            return MissingDocumentPart("vitals");
        }

        var equipment = ImmutableArray.CreateBuilder<EquipmentSlotState>(document.Equipment?.Length ?? 0);
        foreach (var slot in document.Equipment ?? [])
        {
            if (slot is null || !TryParseEnum(slot.Slot, out EquipmentSlot position))
            {
                return InvalidEnum(nameof(CharacterState.Equipment), slot?.Slot ?? "<null>");
            }

            equipment.Add(new EquipmentSlotState(position, new ContentId<ItemDefinition>(slot.Item)));
        }

        try
        {
            var inventory = ImmutableArray.CreateBuilder<InventorySlotState>(document.Inventory?.Length ?? 0);
            foreach (var slot in document.Inventory ?? [])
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

            var hotbar = ImmutableArray.CreateBuilder<HotbarSlotState>(document.Hotbar?.Length ?? 0);
            foreach (var slot in document.Hotbar ?? [])
            {
                if (slot is null)
                {
                    return NullDocumentEntry(nameof(CharacterState.Hotbar));
                }

                hotbar.Add(new HotbarSlotState(slot.Slot, new ContentId<ItemDefinition>(slot.Item)));
            }

            return Result<CharacterState>.Ok(
                new CharacterState(
                    document.SchemaVersion,
                    new ZoneId(document.Zone),
                    new MapId(document.Map),
                    new TilePosition(document.TileX, document.TileY),
                    new WorldPosition(document.WorldX, document.WorldY),
                    facing,
                    new ContentId<ClassDefinition>(document.ClassId),
                    document.DisplayName,
                    document.Level,
                    document.Experience,
                    document.StatPoints,
                    new StatBlock(
                        document.AllocatedStats.Strength,
                        document.AllocatedStats.Endurance,
                        document.AllocatedStats.Intelligence,
                        document.AllocatedStats.Agility,
                        document.AllocatedStats.Will),
                    new Vitals(
                        document.Vitals.Hp,
                        document.Vitals.Mp,
                        document.Vitals.MaxHp,
                        document.Vitals.MaxMp),
                    inventory.ToImmutable(),
                    equipment.ToImmutable(),
                    hotbar.ToImmutable(),
                    document.PartyId,
                    document.PlayedTicks,
                    document.LastSeenAt));
        }
        catch (ArgumentException exception)
        {
            return Result<CharacterState>.Fail(
                PersistenceErrors.InvalidStateError(
                    $"The stored character document violates a durable invariant: {exception.Message}"));
        }
    }

    private static bool TryParseEnum<TEnum>(string? text, out TEnum value)
        where TEnum : struct, Enum =>
        Enum.TryParse(text, ignoreCase: false, out value) && Enum.IsDefined(value);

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
