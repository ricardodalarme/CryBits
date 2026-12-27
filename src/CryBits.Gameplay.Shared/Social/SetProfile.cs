using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Social;

/// <summary>Change what others may see about oneself.</summary>
/// <param name="About">A few words about the player, or empty.</param>
/// <param name="HideLevel">Whether others may not see the level.</param>
/// <param name="HideEquipment">Whether others may not see what is worn.</param>
[Command("rpg.profile_set", PerSecond = 2)]
public readonly partial record struct SetProfile(string About, bool HideLevel, bool HideEquipment);
