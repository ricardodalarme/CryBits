using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Core.Collections;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Characters;

/// <summary>The rules a staff role applies to a character in the world.</summary>
public static class StaffCharacterFlags
{
    /// <summary>Nothing restricted.</summary>
    public const byte None = 0;

    /// <summary>The character cannot trade or drop items to players.</summary>
    public const byte CannotTradeOrDrop = 1;

    /// <summary>The character stays out of rankings.</summary>
    public const byte HiddenFromRankings = 2;

    /// <summary>Whether a flags value carries <see cref="CannotTradeOrDrop"/>.</summary>
    /// <param name="flags">The flags value.</param>
    /// <returns><see langword="true"/> when the character cannot trade or drop.</returns>
    public static bool HasCannotTradeOrDrop(byte flags) => (flags & CannotTradeOrDrop) != 0;

    /// <summary>Whether a flags value carries <see cref="HiddenFromRankings"/>.</summary>
    /// <param name="flags">The flags value.</param>
    /// <returns><see langword="true"/> when the character stays out of rankings.</returns>
    public static bool HasHiddenFromRankings(byte flags) => (flags & HiddenFromRankings) != 0;
}

/// <summary>
/// The durable identity of a player-controlled entity.
/// </summary>
/// <remarks>
/// The name is a <see cref="FixedString64"/> so the component stays unmanaged and never shares a
/// mutable string buffer. A default value has an empty name, an empty class, and the lowest access
/// level, so it can never be mistaken for an authenticated player. The mark, colour and staff flags carry
/// the assigned staff role to the display and to the gameplay rules that must see it.
/// </remarks>
/// <param name="Name">The character name.</param>
/// <param name="Class">The class definition the character follows.</param>
/// <param name="AccessLevel">The administrative access level; zero is an ordinary player.</param>
/// <param name="Mark">The staff role mark shown before the name, or empty for none.</param>
/// <param name="Color">The name colour as <c>0xFFRRGGBB</c>, or zero for the usual one.</param>
/// <param name="StaffFlags">The <see cref="StaffCharacterFlags"/> of the character's staff role.</param>
[Component("rpg.player_profile", SeenBy = Audience.Everyone)]
public readonly record struct PlayerProfile(
    FixedString64 Name,
    ContentId<ClassDefinition> Class,
    byte AccessLevel,
    FixedString64 Mark = default,
    uint Color = 0,
    byte StaffFlags = 0
);
