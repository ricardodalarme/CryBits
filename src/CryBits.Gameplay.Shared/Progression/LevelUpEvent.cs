using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Progression;

/// <summary>
/// A fact: an entity reached a new level.
/// </summary>
/// <remarks>
/// One event is emitted per level gained, so a large experience award can produce several level-up
/// events on the same tick. Derived stats are recomputed by the progression system, not by consumers.
/// </remarks>
/// <param name="Entity">The zone-local handle of the entity that leveled up.</param>
/// <param name="NewLevel">The level the entity now has.</param>
/// <param name="Tick">The tick at which the level was reached.</param>
[Event("rpg.level_up")]
public readonly partial record struct LevelUpEvent(EntityHandle Entity, int NewLevel, Tick Tick);
