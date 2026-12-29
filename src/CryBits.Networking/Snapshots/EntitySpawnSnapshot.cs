using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Networking.Snapshots;

/// <summary>
/// A spawn record: a wire alias was bound to an entity identity.
/// </summary>
/// <param name="Id">The session-scoped alias of the entity.</param>
/// <param name="Key">The durable identity of the entity.</param>
/// <param name="Kind">What the entity represents.</param>
/// <param name="Components">
/// The encoded component set for the new entity. The codec validates the
/// envelope and that the components required by <paramref name="Kind"/> are
/// present; the bytes themselves stay opaque to the protocol.
/// </param>
/// <remarks>
/// A spawn is all-or-nothing: the client never receives a partial entity. The
/// alias is session-scoped and is what updates and despawns refer to. The
/// durable key lets the client pin UI state across alias changes.
/// </remarks>
public readonly record struct EntitySpawnSnapshot(
    WireEntityId Id,
    EntityKey Key,
    EntityKind Kind,
    ReadOnlyMemory<byte> Components
);
