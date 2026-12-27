namespace CryBits.Networking.Handshake;

/// <summary>
/// States of the server side of the handshake.
/// </summary>
/// <remarks>
/// The server never reaches <see cref="Active"/> before it receives
/// <c>ZoneReady</c>, so no zone snapshot can be produced for a client that has
/// not confirmed its zone and content are loaded.
/// </remarks>
public enum ServerHandshakeState : byte
{
    /// <summary>Waiting for <c>ClientHello</c>.</summary>
    AwaitingClientHello = 0,

    /// <summary><c>ServerHello</c> was sent; the connect token's account is being checked.</summary>
    AwaitingAuthResult = 1,

    /// <summary><c>AuthResult</c> was sent; waiting for <c>SelectCharacter</c>.</summary>
    AwaitingSelectCharacter = 2,

    /// <summary><c>ContentManifest</c> was sent; waiting for the manifest to be acknowledged locally.</summary>
    AwaitingContentAck = 3,

    /// <summary>The manifest is acknowledged; waiting for <c>ZoneReady</c>.</summary>
    AwaitingZoneReady = 4,

    /// <summary>The client confirmed the zone; commands and snapshots are allowed.</summary>
    Active = 5,

    /// <summary>The session is closed. The state never leaves this value.</summary>
    Closed = 6,
}
