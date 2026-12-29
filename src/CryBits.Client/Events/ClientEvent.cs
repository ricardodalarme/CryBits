using CryBits.Core.Ids;

namespace CryBits.Client.Events;

/// <summary>
/// One immutable fact for the user interface and the audio layer. A consumer matches on the type; a game adds
/// its own by deriving a record, and publishes it from an event handler of its client module.
/// </summary>
/// <remarks>
/// Entities are named by durable <see cref="EntityKey"/>, never by zone-local handles: the UI outlives one zone,
/// one alias table, and one session.
/// </remarks>
public abstract record ClientEvent
{
    /// <summary>The authoritative tick the fact belongs to.</summary>
    public ulong ServerTick { get; init; }

    /// <summary>The entity the fact is about.</summary>
    public EntityKey Subject { get; init; }

    /// <summary>The second entity involved, or <see cref="EntityKey.Empty"/>.</summary>
    public EntityKey Target { get; init; }
}
