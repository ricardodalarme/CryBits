namespace CryBits.Networking.Handshake;

/// <summary>
/// States of the client side of the handshake.
/// </summary>
/// <remarks>
/// The <c>Authenticating</c>, <c>SelectingCharacter</c>, and
/// <c>LoadingContent</c> states are local: the application does that work
/// off-tick and then submits the corresponding message. The <c>Awaiting*</c>
/// states are network waits with a caller-supplied deadline.
/// </remarks>
public enum ClientHandshakeState : byte
{
    /// <summary>No message has been sent; the transport is still connecting.</summary>
    Connecting = 0,

    /// <summary><c>ClientHello</c> was sent; waiting for <c>ServerHello</c>.</summary>
    AwaitingServerHello = 1,

    /// <summary>The server was accepted; credentials are being produced off-tick.</summary>
    Authenticating = 2,

    /// <summary><c>Authenticate</c> was sent; waiting for <c>AuthResult</c>.</summary>
    AwaitingAuthResult = 3,

    /// <summary>Authentication succeeded; the player is choosing a character off-tick.</summary>
    SelectingCharacter = 4,

    /// <summary><c>SelectCharacter</c> was sent; waiting for <c>ContentManifest</c>.</summary>
    AwaitingContentManifest = 5,

    /// <summary>The manifest arrived; content is being loaded off-tick.</summary>
    LoadingContent = 6,

    /// <summary><c>ZoneReady</c> was sent; waiting for the zone's first frame.</summary>
    AwaitingZoneReady = 7,

    /// <summary>The handshake finished; commands are allowed.</summary>
    Active = 8,

    /// <summary>The session is closed. The state never leaves this value.</summary>
    Closed = 9,
}
