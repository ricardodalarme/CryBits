using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Death;

/// <summary>
/// A fact: an entity died.
/// </summary>
/// <remarks>
/// <para>
/// Death is a state transition, not a despawn: the entity remains in the world until it respawns or is
/// removed. <paramref name="Killer"/> is <see langword="null"/> when no living entity caused the death,
/// which is why it is not modeled as <see cref="EntityHandle.None"/>: the two cases differ for loot,
/// experience, and kill attribution.
/// </para>
/// <para>
/// A non-null <paramref name="Killer"/> is always a handle to a live entity at the tick of the event.
/// <see cref="EntityHandle.None"/> is never a legal value: it would claim an attributable kill by no
/// one, so producers normalize it to <see langword="null"/>.
/// </para>
/// </remarks>
/// <param name="Entity">The zone-local handle of the entity that died.</param>
/// <param name="Killer">The entity credited with the kill, or <see langword="null"/> when there is none.</param>
/// <param name="Tick">The tick at which the entity died.</param>
[Event("rpg.entity_died")]
public readonly partial record struct EntityDiedEvent(EntityHandle Entity, EntityHandle? Killer, Tick Tick);
