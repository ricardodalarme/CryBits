using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Combat;

/// <summary>
/// A weapon or bare hand began a swing or shot, so every watcher can show the wind-up before the blow.
/// </summary>
/// <param name="Attacker">Who swung.</param>
/// <param name="Tick">The tick the wind-up began.</param>
[Event("rpg.swung")]
public readonly partial record struct SwungEvent(EntityHandle Attacker, Tick Tick);
