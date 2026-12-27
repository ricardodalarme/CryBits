using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Combat;

/// <summary>
/// A weapon was swung or shot with nobody under it, so no damage will tell who watches to show the attack.
/// </summary>
/// <param name="Attacker">Who swung.</param>
/// <param name="Tick">When.</param>
[Event("rpg.swung")]
public readonly partial record struct SwungEvent(EntityHandle Attacker, Tick Tick);
