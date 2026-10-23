using CryBits.Core.Ids;

namespace CryBits.Simulation.Ecs;

/// <summary>
/// An immutable record of one structural change in the current tick.
/// </summary>
/// <param name="Kind">What changed.</param>
/// <param name="Entity">The process-local handle the change applied to.</param>
/// <param name="Key">The stable identity of the entity, captured even when the handle is destroyed.</param>
/// <param name="ComponentId">The component identity for component changes, or zero for spawn/despawn.</param>
/// <remarks>
/// Structural changes are facts about the tick, not requests. Replication and presentation read them
/// from <see cref="ChangeSet.StructuralChanges"/> after the tick that produced them.
/// </remarks>
public readonly record struct StructuralChange(
    StructuralChangeKind Kind,
    EntityHandle Entity,
    EntityKey Key,
    ushort ComponentId)
{
    /// <inheritdoc />
    public override string ToString() =>
        ComponentId == 0
            ? $"{Kind} {Entity} {Key}"
            : $"{Kind} {Entity} {Key} component:{ComponentId}";
}
