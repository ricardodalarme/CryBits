using CryBits.Core.Ids;

namespace CryBits.Networking.Snapshots;

/// <summary>
/// An update record: one or more replicated components changed for an entity.
/// </summary>
/// <param name="Id">The session-scoped alias of the entity.</param>
/// <param name="Components">
/// The encoded component set carrying only the changed components. Large
/// components carry their own changed-field mask inside these bytes.
/// </param>
/// <remarks>
/// The alias must already be known from an earlier spawn or alias record; an
/// unknown alias is a protocol error rather than an implicit spawn.
/// </remarks>
public readonly record struct EntityUpdateSnapshot(
    WireEntityId Id,
    ReadOnlyMemory<byte> Components);
