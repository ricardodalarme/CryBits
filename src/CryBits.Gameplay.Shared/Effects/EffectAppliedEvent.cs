using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Combat;

namespace CryBits.Gameplay.Shared.Effects;

/// <summary>
/// A fact: one content effect was applied to a target on behalf of a source.
/// </summary>
/// <remarks>
/// Every effect handler reports its successful application through this value-only fact. The source
/// is the entity the outcome is credited to and logged against (for example the item user or spell
/// caster); the type is the effect's JSON discriminator stored inline so the event remains
/// reference-free and replayable. Damage also emits the dedicated <see cref="DamageDealtEvent"/> so
/// combat kill credit and the client damage feed keep working. The amount is the primary numeric
/// field of the effect (damage or heal points, item amount, experience, or status duration), or zero
/// when the effect has no single amount.
/// </remarks>
/// <param name="Source">The zone-local handle of the entity that caused the effect, or none for an environment.</param>
/// <param name="Target">The zone-local handle of the entity the effect changed.</param>
/// <param name="Type">The bounded effect discriminator, for example <c>heal</c> or <c>mygame.knockback</c>.</param>
/// <param name="Amount">The primary numeric amount of the effect, or zero when it has none.</param>
/// <param name="Depth">The zero-based chain depth at which the effect was applied.</param>
/// <param name="Tick">The tick at which the effect was applied.</param>
public readonly record struct EffectAppliedEvent(
    EntityHandle Source,
    EntityHandle Target,
    FixedString64 Type,
    long Amount,
    int Depth,
    Tick Tick
);
