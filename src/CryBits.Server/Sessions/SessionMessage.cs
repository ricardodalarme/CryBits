using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Messages;

namespace CryBits.Server.Sessions;

/// <summary>
/// One immutable message in a session's bounded inbox.
/// </summary>
/// <remarks>
/// Transport callbacks only construct these values and enqueue them. They must not mutate the world,
/// the database, or the content catalog, and no message carries a mutable reference supplied by the
/// transport. Byte payloads are copied at construction.
/// </remarks>
public abstract record SessionMessage
{
    private SessionMessage()
    {
    }

    /// <summary>The transport accepted the connection.</summary>
    public sealed record TransportAccepted : SessionMessage;

    /// <summary>The client opened the handshake.</summary>
    /// <param name="Hello">The decoded opening message.</param>
    public sealed record ClientHelloReceived(ClientHello Hello) : SessionMessage;

    /// <summary>An authentication attempt was accepted for off-tick processing.</summary>
    public sealed record AuthenticationStarted : SessionMessage;

    /// <summary>The credentials were accepted.</summary>
    /// <param name="AccountId">The authenticated account.</param>
    /// <param name="CredentialVersion">
    /// The account version the credentials were checked against. A credential change at a newer version
    /// supersedes the login.
    /// </param>
    /// <param name="AccessLevel">The account access level copied for administrative authorization.</param>
    public sealed record AuthenticationSucceeded(
        Guid AccountId,
        long CredentialVersion = 0,
        byte AccessLevel = 0) : SessionMessage;

    /// <summary>The credentials were refused.</summary>
    /// <param name="ReasonCode">A stable local reason code, never a password or token.</param>
    public sealed record AuthenticationFailed(string ReasonCode) : SessionMessage;

    /// <summary>The client began choosing a character.</summary>
    public sealed record CharacterSelectionStarted : SessionMessage;

    /// <summary>The client chose a character that belongs to its account.</summary>
    /// <param name="CharacterId">The selected character.</param>
    public sealed record CharacterSelected(Guid CharacterId) : SessionMessage;

    /// <summary>The character and its content finished loading.</summary>
    public sealed record ContentLoaded : SessionMessage;

    /// <summary>The client confirmed its zone and content are ready.</summary>
    /// <param name="Ready">The decoded readiness message.</param>
    public sealed record ZoneReadyReceived(ZoneReady Ready) : SessionMessage;

    /// <summary>The session entered its zone.</summary>
    public sealed record ZoneEntered : SessionMessage;

    /// <summary>The authoritative tick spawned the session's character in its zone.</summary>
    /// <param name="Zone">The zone the character entered.</param>
    /// <param name="Handle">The zone-local handle of the spawned entity.</param>
    /// <param name="Key">The durable character key bound to the entity.</param>
    public sealed record CharacterSpawned(ZoneId Zone, EntityHandle Handle, EntityKey Key) : SessionMessage;

    /// <summary>The authoritative tick refused to spawn the session's character.</summary>
    /// <param name="Zone">The zone the character attempted to enter.</param>
    /// <param name="Code">The stable character error code.</param>
    /// <param name="Detail">The deterministic, non-sensitive explanation.</param>
    public sealed record CharacterSpawnFailed(ZoneId Zone, string Code, string Detail) : SessionMessage;

    /// <summary>A command payload arrived from the transport.</summary>
    /// <param name="Channel">The channel it arrived on.</param>
    /// <param name="Payload">A private copy of the payload bytes.</param>
    public sealed record CommandPayload(ChannelKind Channel, ReadOnlyMemory<byte> Payload) : SessionMessage
    {
        /// <summary>Creates a message that owns a private copy of <paramref name="payload"/>.</summary>
        /// <param name="channel">The channel the payload arrived on.</param>
        /// <param name="payload">The transport buffer; it is copied before this call returns.</param>
        /// <returns>An immutable message.</returns>
        public static CommandPayload CopyOf(ChannelKind channel, ReadOnlyMemory<byte> payload) =>
            new(channel, payload.ToArray());
    }

    /// <summary>The client acknowledged the snapshots and the inputs it has applied.</summary>
    /// <param name="SnapshotSequence">The newest snapshot baseline the client adopted; zero for none.</param>
    /// <param name="InputSequence">The newest input sequence the client applied; zero for none.</param>
    /// <param name="Zone">The zone the sequences belong to; empty for the observed zone.</param>
    /// <remarks>
    /// This is a replica fact, not a command: it changes no world state and is never converted into a typed
    /// command. The session actor applies it to its observer state, which the tick's handoff copies into the
    /// interest state the snapshot builder reads as the baseline.
    /// </remarks>
    public sealed record SnapshotAcknowledged(uint SnapshotSequence, uint InputSequence, ZoneId Zone = default)
        : SessionMessage;

    /// <summary>The peer reported a terminal protocol error.</summary>
    /// <param name="Error">The decoded rejection.</param>
    public sealed record PeerProtocolError(ProtocolError Error) : SessionMessage;

    /// <summary>The client requested a disconnect.</summary>
    /// <param name="Reason">Why the client left.</param>
    public sealed record Disconnect(SessionCloseReason Reason) : SessionMessage;

    /// <summary>The server requested a graceful drain.</summary>
    /// <param name="Reason">Why the session is draining.</param>
    public sealed record BeginDrain(SessionCloseReason Reason) : SessionMessage;

    /// <summary>The transport reported that its session closed.</summary>
    /// <param name="Reason">Why the transport closed.</param>
    public sealed record TransportClosed(SessionCloseReason Reason) : SessionMessage;
}
