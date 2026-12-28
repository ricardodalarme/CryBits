using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Server.Replication.Events;
using CryBits.Server.Replication.Interest;
using CryBits.Server.Replication.Snapshots;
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
    /// <param name="observer">The observer whose alias table resolves the session's facts.</param>
    public ServerObserverReplication(
        SessionId session,
        ZoneId zone,
        EntityKey characterKey,
        EntityHandle localPlayer,
        SnapshotSender sender,
        GameplayEventEmitter emitter,
        ObserverInterest? observer = null
    )
    {
        Session = session;
        Zone = zone;
        CharacterKey = characterKey;
        LocalPlayer = localPlayer;
        Sender = sender;
        Emitter = emitter;
        Observer = observer;
    }

    /// <summary>The session identity.</summary>
    public SessionId Session { get; }

    /// <summary>The zone whose builder encodes this observer's snapshots.</summary>
    public ZoneId Zone { get; set; }

    /// <summary>The durable key of the session's character, bound to the persistence boundary.</summary>
    public EntityKey CharacterKey { get; }

    /// <summary>The interest radius the observer was registered with.</summary>
    /// <remarks>
    /// Recovery restores this, not a policy default: a host may register a zone with a different radius than
    /// the server options, and the observer must return to the radius its zone actually chose.
    /// </remarks>
    public int BaseRadiusChunks { get; init; }

    /// <summary>The zone-local handle of the character, refreshed every tick.</summary>
    public EntityHandle LocalPlayer { get; set; }

    /// <summary>The snapshot and keyframe sender of the session.</summary>
    public SnapshotSender Sender { get; }

    /// <summary>The typed event emitter of the session.</summary>
    public GameplayEventEmitter Emitter { get; }

    /// <summary>The observer whose alias table resolves the session's facts, when bound.</summary>
    public ObserverInterest? Observer { get; }

    /// <summary>
    /// Whether the "this client needs a fresh session" fact was already reported for this observer.
    /// </summary>
    /// <remarks>
    /// The condition is permanent (aliases are never reused), and the flow hint repeats it on every build, so
    /// an unmetered log would emit at the tick rate for the rest of the session. One report per observer is
    /// enough for an operator; the metric keeps counting it.
    /// </remarks>
    public bool ReconnectReported { get; set; }

    /// <summary>
    /// The number of consecutive replication attempts whose measured backlog stayed below the slow-client
    /// threshold while a radius reduction was outstanding.
    /// </summary>
    /// <remarks>
    /// Recovery is deliberately not immediate: a client that just caught up must stay on the reduced radius
    /// for a few clean attempts before it gets the full interest set back, or a marginal link would oscillate
    /// every tick. A build with a high backlog resets the count to zero. A coalesced attempt counts: its hint
    /// still reports the backlog read from the ledger on that tick, even though no payload was encoded.
    /// </remarks>
    public int CleanBuilds { get; set; }

    /// <summary>Whether the observer's radius is currently reduced by the slow-client policy.</summary>
    public bool RadiusReduced { get; set; }

    /// <summary>The party registry revision last applied to the observer's interest state.</summary>
    public int PartyRevision { get; set; } = -1;
}
