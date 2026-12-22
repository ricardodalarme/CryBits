namespace CryBits.Networking.Handshake;

/// <summary>What the caller must do after a handshake step.</summary>
/// <remarks>
/// The state machines never touch the network, the clock, or the database. They
/// accept already-decoded messages and tell the caller which message to send
/// next, so authentication and content loading stay off the simulation tick.
/// </remarks>
public enum HandshakeAction : byte
{
    /// <summary>The step was accepted and no message needs to be sent.</summary>
    None = 0,

    /// <summary>Send <c>ClientHello</c> on the control channel.</summary>
    SendClientHello = 1,

    /// <summary>Send <c>ServerHello</c> on the control channel.</summary>
    SendServerHello = 2,

    /// <summary>Run authentication off-tick, then submit an <c>AuthResult</c>.</summary>
    ProcessAuthentication = 3,

    /// <summary>Send <c>Authenticate</c> on the control channel.</summary>
    SendAuthenticate = 4,

    /// <summary>Send <c>AuthResult</c> on the control channel.</summary>
    SendAuthResult = 5,

    /// <summary>Send <c>SelectCharacter</c> on the control channel.</summary>
    SendSelectCharacter = 6,

    /// <summary>Send <c>ContentManifest</c> on the control channel.</summary>
    SendContentManifest = 7,

    /// <summary>Send <c>ZoneReady</c> on the control channel.</summary>
    SendZoneReady = 8,

    /// <summary>The handshake finished; the session is active.</summary>
    Completed = 9,

    /// <summary>Send <c>ProtocolError</c> and close the session.</summary>
    Reject = 10,

    /// <summary>
    /// The peer rejected the session; close the transport without replying. A
    /// receiver must never answer a peer <c>ProtocolError</c> with another one.
    /// </summary>
    Terminated = 11,
}
