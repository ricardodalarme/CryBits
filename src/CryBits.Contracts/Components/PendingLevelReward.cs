using CryBits.Contracts.Modules;

namespace CryBits.Contracts.Components;

/// <summary>
/// The lowest level whose class reward a character has not received, because it did not fit in the bag.
/// </summary>
/// <remarks>
/// The component is saved with the character. Once added it is zeroed, never removed: a removed
/// component would leave the older saved section in place and pay the reward again.
/// </remarks>
/// <param name="Level">The lowest level still owed, or zero when nothing is owed.</param>
/// <param name="Told">Whether the player was already told that the reward is waiting.</param>
[Component("rpg.level_reward", Saved = true)]
public readonly record struct PendingLevelReward(int Level, bool Told = false);
