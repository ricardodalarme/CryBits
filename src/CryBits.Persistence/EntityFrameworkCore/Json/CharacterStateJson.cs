using System.Text.Json;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Results;
using CryBits.Persistence.Records;

namespace CryBits.Persistence.EntityFrameworkCore.Json;

/// <summary>
/// Converts a <see cref="CharacterState"/> to and from its stored text: the goods and sections columns of a
/// character row, and the whole state inside a tick recording.
/// </summary>
/// <remarks>Serialization is source-generated: no reflection serializer runs at runtime.</remarks>
public static class CharacterStateJson
{
    /// <summary>Serializes a whole character state.</summary>
    /// <param name="state">The state.</param>
    /// <returns>Compact JSON text.</returns>
    public static string Serialize(CharacterState state) =>
        JsonSerializer.Serialize(ToSaved(state), CharacterStateJsonContext.Default.SavedCharacter);

    /// <summary>Reads a whole character state.</summary>
    /// <param name="json">The text <see cref="Serialize"/> wrote.</param>
    /// <returns>The state, or <c>persistence.invalid_state</c> when the text is not readable.</returns>
    public static Result<CharacterState> TryDeserialize(string json) =>
        Read(() => FromSaved(Parse(json, CharacterStateJsonContext.Default.SavedCharacter)));

    internal static SavedCharacter ToSaved(CharacterState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new SavedCharacter(
            state.Zone.Value,
            state.Map.Value,
            state.World.X,
            state.World.Y,
            state.Facing.ToString(),
            state.ClassId.Value,
            state.DisplayName,
            state.Level,
            state.PlayedTicks,
            state.LastSeenAt,
            new SavedGoods(
                [.. state.Inventory.Select(slot => new SavedStack(slot.Slot, slot.Item.Value, slot.Amount))],
                [.. state.Equipment.Select(slot => new SavedWorn(slot.Slot.ToString(), slot.Item.Value))],
                [
                    .. state.CustomEquipment.Select(slot => new SavedCustomWorn(
                        slot.SlotKey,
                        slot.Copy,
                        slot.Item.Value
                    )),
                ],
                [.. state.Owed.Select(owed => new SavedOwed(owed.Item.Value, owed.Amount, owed.MaxStack))]
            ),
            [.. state.Sections.Select(section => new SavedSection(section.Name, section.Version, section.Data))],
            state.Floor
        );
    }

    /// <summary>Builds the state, throwing on anything a durable invariant refuses.</summary>
    internal static CharacterState FromSaved(SavedCharacter saved) =>
        new(
            new ZoneId(saved.Zone),
            new MapId(saved.Map),
            new WorldPosition(saved.X, saved.Y),
            Named<Direction>(saved.Facing),
            new ContentId<ClassDefinition>(saved.ClassId),
            saved.DisplayName,
            saved.Level,
            [.. saved.Goods.Bag.Select(slot => new InventorySlotState(slot.Slot, new(slot.Item), slot.Amount))],
            [
                .. saved.Goods.Worn.Select(slot => new EquipmentSlotState(
                    Named<EquipmentSlot>(slot.Slot),
                    new(slot.Item)
                )),
            ],
            saved.PlayedTicks,
            saved.LastSeenAt,
            [.. saved.Sections.Select(section => new StoredModuleSection(section.Name, section.Version, section.Data))],
            [
                .. saved.Goods.CustomWorn.Select(slot => new CustomEquipmentSlotState(
                    slot.SlotKey,
                    slot.Copy,
                    new(slot.Item)
                )),
            ],
            [.. saved.Goods.Owed.Select(owed => new OwedItemState(new(owed.Item), owed.Amount, owed.MaxStack))],
            saved.Floor
        );

    internal static T Parse<T>(string json, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
        where T : class =>
        JsonSerializer.Deserialize(json, type) ?? throw new JsonException("The stored text is null.");

    /// <summary>Turns every way stored data can be unreadable into one failure.</summary>
    internal static Result<T> Read<T>(Func<T> read)
    {
        try
        {
            return Result<T>.Ok(read());
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or NullReferenceException)
        {
            return Result<T>.Fail(
                PersistenceErrors.InvalidStateError($"The stored character cannot be read: {exception.Message}")
            );
        }
    }

    private static TEnum Named<TEnum>(string name)
        where TEnum : struct, Enum =>
        Enum.TryParse(name, ignoreCase: false, out TEnum value) && Enum.IsDefined(value)
            ? value
            : throw new ArgumentException($"'{name}' is not a {typeof(TEnum).Name}.");
}
