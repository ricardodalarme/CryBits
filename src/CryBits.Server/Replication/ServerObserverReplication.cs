using CryBits.Core.Ids;
using CryBits.Net.Abstractions;
using CryBits.Server.Interest;
using CryBits.Server.Sessions;

namespace CryBits.Server.Replication;

/// <summary>
/// The replication state of one observer: its sender, its event emitter, and the entity it owns.
/// </summary>
/// <remarks>
/// <para>
/// The value is tick-thread state owned by the replication host. It pairs the two outbound seams of one
/// session with the tick-side interest state, so a snapshot and an event can never be framed on one
/// session and encoded against another session's aliases.
/// </para>
/// <para>
/// <see cref="Sender"/> frames through <see cref="ISessionFrames"/> and sends snapshots through the
/// unframed snapshot lane (ADR-039a); <see cref="Emitter"/> frames only through
/// <see cref="ISessionFrames"/>, which owns the single per-channel sequence authority (ADR-056).
/// </para>
/// </remarks>
internal sealed class ServerObserverReplication
{
    /// <summary>Creates the replication state of one observer.</summary>
    /// <param name="session">The session identity.</param>
    /// <param name="zone">The zone the observer observes.</param>
    /// <param name="characterKey">The durable key of the session's character.</param>
    /// <param name="localPlayer">The zone-local handle of the character at registration.</param>
    /// <param name="sender">The snapshot and keyframe sender of the session.</param>
    /// <param name="emitter">The event emitter of the session.</param>
    public ServerObserverReplication(
        SessionId session,
        ZoneId zone,
        EntityKey characterKey,
        EntityHandle localPlayer,
        SnapshotSender sender,
        GameplayEventEmitter emitter)
    {
        Session = session;
        Zone = zone;
        CharacterKey = characterKey;
        LocalPlayer = localPlayer;
        Sender = sender;
        Emitter = emitter;
    }

    /// <summary>The session identity.</summary>
    public SessionId Session { get; }

    /// <summary>The zone whose builder encodes this observer's snapshots.</summary>
    public ZoneId Zone { get; set; }

    /// <summary>The durable key of the session's character, bound to the persistence boundary.</summary>
    public EntityKey CharacterKey { get; }

    /// <summary>The zone-local handle of the character, refreshed every tick.</summary>
    public EntityHandle LocalPlayer { get; set; }

    /// <summary>The snapshot and keyframe sender of the session.</summary>
    public SnapshotSender Sender { get; }

    /// <summary>The typed event emitter of the session.</summary>
    public GameplayEventEmitter Emitter { get; }
}
