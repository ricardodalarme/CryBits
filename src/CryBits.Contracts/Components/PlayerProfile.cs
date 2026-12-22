using CryBits.Content.Definitions;
using CryBits.Core.Collections;
using CryBits.Core.Ids;

namespace CryBits.Simulation.Contracts.Components;

/// <summary>
/// The durable identity of a player-controlled entity.
/// </summary>
/// <remarks>
/// The name is a <see cref="FixedString64"/> so the component stays unmanaged and never shares a
/// mutable string buffer. A default value has an empty name, an empty class, and the lowest access
/// level, so it can never be mistaken for an authenticated player.
/// </remarks>
/// <param name="Name">The character name.</param>
/// <param name="Class">The class definition the character follows.</param>
/// <param name="AccessLevel">The administrative access level; zero is an ordinary player.</param>
public readonly record struct PlayerProfile(
    FixedString64 Name,
    ContentId<ClassDefinition> Class,
    byte AccessLevel);
