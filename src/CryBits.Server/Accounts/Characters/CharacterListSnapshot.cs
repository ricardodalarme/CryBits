using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Networking.Messages;

namespace CryBits.Server.Accounts.Characters;

/// <summary>The character selection rows a handshake sends back.</summary>
/// <param name="Error">The refusal shown on the list, or <see cref="AccountError.None"/>.</param>
/// <param name="Summaries">The fixed character slots.</param>
public sealed record CharacterListSnapshot(AccountError Error, ImmutableArray<CharacterSummary> Summaries)
{
    /// <summary>Builds a list of empty slots carrying one refusal.</summary>
    /// <param name="error">The refusal.</param>
    /// <returns>The list snapshot.</returns>
    public static CharacterListSnapshot Empty(AccountError error)
    {
        var empty = new CharacterSummary[CharacterService.MaxPerAccount];
        for (var slot = 0; slot < empty.Length; slot++)
        {
            empty[slot] = new CharacterSummary(Guid.Empty, string.Empty, Guid.Empty, 0);
        }

        return new CharacterListSnapshot(error, [.. empty]);
    }

    /// <summary>Builds the list rows from the account's stored entries.</summary>
    /// <param name="entries">The entries, ordered by normalized name.</param>
    /// <param name="content">The pinned content, or <see langword="null"/>.</param>
    /// <param name="error">The refusal shown on the list.</param>
    /// <returns>The list snapshot.</returns>
    public static CharacterListSnapshot Of(
        ImmutableArray<CharacterListEntry> entries,
        ContentSnapshot? content,
        AccountError error
    )
    {
        var summaries = new CharacterSummary[CharacterService.MaxPerAccount];

        for (var slot = 0; slot < summaries.Length; slot++)
        {
            if (slot < entries.Length)
            {
                var entry = entries[slot];
                summaries[slot] = new CharacterSummary(
                    entry.CharacterId,
                    entry.Name,
                    entry.ClassId.Value,
                    (ushort)Math.Clamp(entry.Level, 0, ushort.MaxValue),
                    ShownLook(entry, content),
                    ShownEquipment(entry, content)
                );
            }
            else
            {
                summaries[slot] = new CharacterSummary(Guid.Empty, string.Empty, Guid.Empty, 0);
            }
        }

        return new CharacterListSnapshot(error, [.. summaries]);
    }

    // The same rule as entering the world: a look the class no longer offers becomes its first one.
    private static Guid ShownLook(CharacterListEntry entry, ContentSnapshot? content) =>
        entry.LookId != Guid.Empty
        && content is not null
        && content.Definitions.Classes.TryGet(entry.ClassId, out var definition)
        && !definition.Looks.IsEmpty
        && !definition.TryGetLook(entry.LookId, out _)
            ? definition.Looks[0].Id.Value
            : entry.LookId;

    // Only items that change the look are listed, as other players are told in the world.
    private static ImmutableArray<Guid> ShownEquipment(CharacterListEntry entry, ContentSnapshot? content)
    {
        if (content is null)
        {
            return [];
        }

        var slots = new Guid[EquipmentSlotCatalog.MaxTotalSlots];
        var used = 0;

        void Wear(int index, ContentId<ItemDefinition> item)
        {
            if (
                index >= 0
                && index < slots.Length
                && content.Definitions.Items.TryGet(item, out var definition)
                && definition.Appearance is not null
            )
            {
                slots[index] = item.Value;
                used = Math.Max(used, index + 1);
            }
        }

        foreach (var slot in entry.Equipment.IsDefault ? [] : entry.Equipment)
        {
            Wear((int)slot.Slot, slot.Item);
        }

        foreach (var slot in entry.CustomEquipment.IsDefault ? [] : entry.CustomEquipment)
        {
            Wear(EquipmentSlotCatalog.IndexOf(content.Definitions, slot.SlotKey, slot.Copy), slot.Item);
        }

        return [.. slots.AsSpan(0, used)];
    }
}
