using CryBits.Networking.Messages;

namespace CryBits.Client.Login;

/// <summary>The stable failure classes of a TLS login or trust check.</summary>
public enum LoginEndpointErrorCode
{
    /// <summary>No failure.</summary>
    None = 0,

    /// <summary>The login endpoint could not be reached.</summary>
    Network = 1,

    /// <summary>The TLS handshake or response did not complete in time.</summary>
    Timeout = 2,

    /// <summary>No trust record exists and no owner fingerprint was provided.</summary>
    TrustRequired = 3,

    /// <summary>The presented certificate did not match the saved pin or owner fingerprint.</summary>
    PinMismatch = 4,

    /// <summary>The player cancelled pin entry; nothing was stored.</summary>
    PinEntryCancelled = 5,

    /// <summary>The certificate failed validity, key, EKU, key usage, SAN or chain validation.</summary>
    CertificateInvalid = 6,

    /// <summary>The server answered with a protocol error or malformed frame.</summary>
    Protocol = 7,

    /// <summary>The saved trust record disagrees with the configured mode or is malformed.</summary>
    TrustStoreConflict = 8,
}

/// <summary>A player-safe login endpoint failure. It never contains a password or token.</summary>
public sealed class LoginEndpointException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="code">The stable failure class.</param>
    /// <param name="message">The player-safe explanation.</param>
    /// <param name="inner">The underlying failure, when any.</param>
    public LoginEndpointException(LoginEndpointErrorCode code, string message, Exception? inner = null)
        : base(message, inner)
    {
        Code = code;
    }

    /// <summary>The failure class.</summary>
    public LoginEndpointErrorCode Code { get; }

    /// <summary>The observed SHA-256 fingerprint when trust failed, or empty.</summary>
    public string Fingerprint { get; init; } = string.Empty;

    /// <summary>The canonical <c>host:port</c> the failed trust check addressed, or empty.</summary>
    public string Endpoint { get; init; } = string.Empty;

    /// <summary>The server's stable account error, when the login reply refused the credentials.</summary>
    public AccountError AccountError { get; init; }
}
