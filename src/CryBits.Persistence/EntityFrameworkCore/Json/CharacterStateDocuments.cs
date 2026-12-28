using System.Text.Json.Serialization;

namespace CryBits.Persistence.EntityFrameworkCore.Json;

// The stored shapes. Every enum is stored as its name, so reordering one cannot corrupt a saved character.
internal sealed record SavedCharacter(
    Guid Zone,
    Guid Map,
    int X,
    int Y,
    string Facing,
    Guid ClassId,
    string DisplayName,
    int Level,
    long PlayedTicks,
    DateTimeOffset LastSeenAt,
    SavedGoods Goods,
    SavedSection[] Sections,
    int Floor = 0
);

internal sealed record SavedGoods(SavedStack[] Bag, SavedWorn[] Worn, SavedCustomWorn[] CustomWorn, SavedOwed[] Owed);

internal sealed record SavedStack(int Slot, Guid Item, int Amount);

internal sealed record SavedWorn(string Slot, Guid Item);

internal sealed record SavedCustomWorn(string SlotKey, int Copy, Guid Item);

internal sealed record SavedOwed(Guid Item, int Amount, int MaxStack);

internal sealed record SavedSection(string Name, int Version, string Data);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    RespectRequiredConstructorParameters = true,
    RespectNullableAnnotations = true,
    WriteIndented = false
)]
[JsonSerializable(typeof(SavedCharacter))]
[JsonSerializable(typeof(SavedGoods))]
[JsonSerializable(typeof(SavedSection[]))]
internal sealed partial class CharacterStateJsonContext : JsonSerializerContext;
