namespace CryBits.Networking.Abstractions;

/// <summary>
/// The logical stream a payload belongs to.
/// </summary>
/// <remarks>
/// Channels are isolated from each other: a saturated <see cref="Bulk"/> stream must never delay a
/// <see cref="Control"/> or <see cref="Commands"/> payload. Each channel carries its own sequence
/// numbers and its own queue, so head-of-line blocking is confined to the channel that causes it.
/// </remarks>
public enum ChannelKind
{
    /// <summary>Handshake, keep-alive, and close control messages. Highest priority.</summary>
    Control = 0,

    /// <summary>Player input and command requests.</summary>
    Commands = 1,

    /// <summary>Bulk transfers such as content or asset payloads.</summary>
    Bulk = 2,

    /// <summary>World snapshots and replication traffic.</summary>
    Snapshots = 3,

    /// <summary>MovementState input repeated until acknowledged; unreliable, newest input wins.</summary>
    Movement = 4,
}
