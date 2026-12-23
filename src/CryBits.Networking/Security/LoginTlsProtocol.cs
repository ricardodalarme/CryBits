using System.Net.Security;
using System.Security.Authentication;

namespace CryBits.Networking.Security;

/// <summary>
/// The TLS protocol settings of the login endpoint and client.
/// </summary>
/// <remarks>
/// TLS 1.3 only is the target. The macOS SslStream backend rejects the TLS 1.3 protocol selector, so
/// on that platform the login uses TLS 1.2 with an ECDHE + AES-GCM cipher policy; both ends still
/// refuse any lower protocol. On Linux and Windows only TLS 1.3 is offered.
/// </remarks>
public static class LoginTlsProtocol
{
    /// <summary>The protocol list offered on the login listener and client.</summary>
    public static SslProtocols EnabledProtocols =>
        OperatingSystem.IsMacOS() ? SslProtocols.Tls12 : SslProtocols.Tls13;

    /// <summary>The exact protocol a login handshake must negotiate.</summary>
    public static SslProtocols RequiredProtocol => EnabledProtocols;

    /// <summary>The cipher suite policy when the platform needs one to keep only AEAD suites.</summary>
    public static CipherSuitesPolicy? CipherPolicy
    {
        get
        {
            if (!OperatingSystem.IsMacOS())
            {
                return null;
            }

            return new CipherSuitesPolicy(
            [
                TlsCipherSuite.TLS_ECDHE_ECDSA_WITH_AES_256_GCM_SHA384,
                TlsCipherSuite.TLS_ECDHE_ECDSA_WITH_AES_128_GCM_SHA256,
                TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384,
                TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256,
            ]);
        }
    }

    /// <summary>Returns whether a negotiated protocol is the exact required one.</summary>
    /// <param name="protocol">The negotiated protocol.</param>
    /// <returns><see langword="true"/> for the required protocol only.</returns>
    public static bool IsAcceptable(SslProtocols protocol) => protocol == RequiredProtocol;
}
