using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Ai;

/// <summary>
/// The server-side threat target of an entity.
/// </summary>
/// <remarks>
/// <para>
/// The component holds a process-local <see cref="EntityHandle"/>, so it is server-only and never
/// replicated. <see cref="EntityHandle.None"/> is the explicit "no target" sentinel: construct the
/// component with it instead of relying on <c>default</c>.
/// </para>
/// <para>
/// A default handle is <c>(0, 0)</c>, which is a valid entity slot, not <see cref="EntityHandle.None"/>.
/// Always test <see cref="HasTarget"/> instead of comparing <see cref="Target"/> with
/// <c>default</c>; a default-constructed component reports a target even though no system assigned one.
/// </para>
/// </remarks>
/// <param name="Target">The entity with the highest threat, or <see cref="EntityHandle.None"/>.</param>
/// <param name="Threat">The accumulated threat against <paramref name="Target"/>.</param>
/// <param name="LastUpdatedTick">The tick at which the threat was last recalculated.</param>
[Component("rpg.aggro")]
public readonly record struct Aggro(EntityHandle Target, int Threat, long LastUpdatedTick) : IPlaceBound<Aggro>
{
    /// <inheritdoc />
    public static Aggro AtNewPlace(Aggro value) => new(EntityHandle.None, 0, 0);

    /// <summary>Gets a value indicating whether this entity currently has a threat target.</summary>
    /// <remarks>
    /// This is the only correct "has a target" test: <c>default(EntityHandle)</c> is a valid handle, so a
    /// default-constructed component is not target-free.
    /// </remarks>
    public bool HasTarget => !Target.IsNone;
}
