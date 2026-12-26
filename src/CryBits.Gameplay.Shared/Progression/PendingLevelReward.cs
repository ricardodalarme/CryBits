using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Progression;

/// <summary>
/// The lowest level whose class reward a character has not received, because it did not fit in the bag.
/// </summary>
/// <remarks>
/// The component is saved with the character. Once added it is zeroed, never removed: a removed
/// component would leave the older saved section in place and pay the reward again.
/// </remarks>
/// <param name="Level">The lowest level still owed, or zero when nothing is owed.</param>
/// <param name="Told">Whether the player was already told that the reward is waiting.</param>
/// <param name="Rewarded">
/// The level up to which rewards were already received before the character started over at level 1.
/// Rewards are only owed above it.
/// </param>
[Component("rpg.level_reward", Saved = true, Version = 1)]
public readonly record struct PendingLevelReward(int Level, bool Told = false, ushort Rewarded = 0);
