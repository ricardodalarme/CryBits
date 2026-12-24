using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Networking.Messages;
using CryBits.Persistence.Models;

namespace CryBits.Server.Characters;

/// <summary>Builds the create request for a new character from the game's classes.</summary>
public static class NewCharacter
{
    /// <summary>
    /// Places a new character at its class start with the class items and a look the class offers.
    /// </summary>
    /// <param name="content">The live content.</param>
    /// <param name="classId">The class, or empty for the game's first unlocked class.</param>
    /// <param name="name">The character name.</param>
    /// <param name="lookId">
    /// The look the player chose, or empty to take the class's first offered look. A non-empty look
    /// that the class does not offer is refused.
    /// </param>
    /// <param name="request">The request when creation is allowed.</param>
    /// <returns>
    /// <see cref="AccountError.None"/> when the request was built, otherwise the refusal reason.
    /// </returns>
    public static AccountError TryCreate(
        ContentSnapshot content,
        Guid classId,
        string name,
        Guid lookId,
        out CreateCharacterRequest? request)
    {
        ArgumentNullException.ThrowIfNull(content);
        request = null;

        ClassDefinition? chosen = null;
        foreach (var candidate in content.Definitions.Classes.All)
        {
            // A locked class is reached only by changing class in the game.
            if (!candidate.Locked && (classId == Guid.Empty || candidate.Id.Value == classId))
            {
                chosen = candidate;
                break;
            }
        }

        if (chosen is null || !content.Maps.TryGet(chosen.StartMap, out var map))
        {
            return AccountError.UnknownClass;
        }

        Guid selectedLook;
        if (lookId == Guid.Empty)
        {
            selectedLook = chosen.Looks.Length > 0 ? chosen.Looks[0].Id.Value : Guid.Empty;
        }
        else if (chosen.TryGetLook(lookId, out _))
        {
            selectedLook = lookId;
        }
        else
        {
            return AccountError.UnknownLook;
        }

        var inventory = chosen.StartingItems
            .Take(InventorySlotState.Capacity)
            .Select(static (stack, slot) => new InventorySlotState(slot, stack.Item, stack.Amount))
            .ToImmutableArray();

        request = new CreateCharacterRequest(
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
            Inventory: inventory,
            LookId: selectedLook);
        return AccountError.None;
    }

    /// <summary>Places a new character at its class start with the class items.</summary>
    /// <param name="content">The live content.</param>
    /// <param name="classId">The class, or empty for the game's first unlocked class.</param>
    /// <param name="name">The character name.</param>
    /// <returns>The request, or <see langword="null"/> when the class, look or start map is not in the game.</returns>
    public static CreateCharacterRequest? For(ContentSnapshot content, Guid classId, string name) =>
        For(content, classId, name, Guid.Empty);

    /// <summary>Places a new character with a chosen look.</summary>
    /// <param name="content">The live content.</param>
    /// <param name="classId">The class, or empty for the game's first unlocked class.</param>
    /// <param name="name">The character name.</param>
    /// <param name="lookId">The chosen look, or empty for the class's first offered look.</param>
    /// <returns>The request, or <see langword="null"/> when creation is refused.</returns>
    public static CreateCharacterRequest? For(ContentSnapshot content, Guid classId, string name, Guid lookId) =>
        TryCreate(content, classId, name, lookId, out var request) == AccountError.None
            ? request
            : null;
}
