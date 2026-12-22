using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Persistence.Models;

namespace CryBits.Server.Characters;

/// <summary>Builds the create request for a new character from the game's classes.</summary>
public static class NewCharacter
{
    /// <summary>Places a new character at its class start with the class items.</summary>
    /// <param name="content">The live content.</param>
    /// <param name="classId">The class, or empty for the game's first class.</param>
    /// <param name="name">The character name.</param>
    /// <returns>The request, or <see langword="null"/> when the class or its start map is not in the game.</returns>
    public static CreateCharacterRequest? For(ContentSnapshot content, Guid classId, string name)
    {
        ArgumentNullException.ThrowIfNull(content);

        ClassDefinition? chosen = null;
        foreach (var candidate in content.Definitions.Classes.All)
        {
            if (classId == Guid.Empty || candidate.Id.Value == classId)
            {
                chosen = candidate;
                break;
            }
        }

        if (chosen is null || !content.Maps.TryGet(chosen.StartMap, out var map))
        {
            return null;
        }

        var inventory = chosen.StartingItems
            .Take(InventorySlotState.Capacity)
            .Select(static (stack, slot) => new InventorySlotState(slot, stack.Item, stack.Amount))
            .ToImmutableArray();

        return new CreateCharacterRequest(
            name,
            chosen.Id,
            map.Definition.Zone,
            chosen.StartMap,
            chosen.StartPosition,
            chosen.StartPosition.ToWorldCenter(),
            chosen.StartDirection,
            content.Revision,
            Level: 1,
            MaxHp: chosen.BaseVitals.MaxHp,
            MaxMp: chosen.BaseVitals.MaxMp,
            Inventory: inventory);
    }
}
