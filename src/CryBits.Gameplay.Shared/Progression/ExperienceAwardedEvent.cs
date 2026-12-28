using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Progression;

/// <summary>
/// A fact: an entity gained experience.
/// </summary>
/// <remarks>
/// The amount is the share actually awarded to this entity, after any party split. Experience is a
/// <see cref="long"/> because the accumulated total can outgrow a <see cref="int"/>.
/// </remarks>
/// <param name="Entity">The zone-local handle of the entity that gained experience.</param>
/// <param name="Amount">The experience awarded.</param>
/// <param name="Tick">The tick at which the experience was awarded.</param>
[Event("rpg.experience_awarded")]
public readonly partial record struct ExperienceAwardedEvent(EntityHandle Entity, long Amount, Tick Tick);
