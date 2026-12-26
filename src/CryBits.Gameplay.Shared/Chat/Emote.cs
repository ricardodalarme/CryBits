using CryBits.Contracts.Modules;
using CryBits.Core.Collections;

namespace CryBits.Gameplay.Shared.Chat;

/// <summary>An animation a player started by name, such as sitting. It is only for show.</summary>
/// <param name="Name">The animation, or empty for none.</param>
/// <param name="StartTick">The tick it started, so starting it again plays it again.</param>
[Component("rpg.emote", SeenBy = Audience.Everyone)]
public readonly record struct Emote(FixedString32 Name, long StartTick)
{
    /// <summary>No animation.</summary>
    public static Emote None => default;
}
