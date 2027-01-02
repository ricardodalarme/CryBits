using System.Net.Security;
using System.Security.Authentication;

namespace CryBits.Networking.Security;

/// <summary>
/// The TLS protocol settings of the login endpoint and client.
/// </summary>
/// <remarks>
/// Both ends offer TLS 1.2 and 1.3 on every system, so any two of them agree: macOS SslStream speaks
/// only 1.2, and a Linux server must still accept it. Only ECDHE suites with an AEAD cipher are
/// allowed where .NET lets us choose. Windows has no policy API and keeps the system's suites.
/// </remarks>
public static class LoginTlsProtocol
{
    /// <summary>The protocol list offered on the login listener and client.</summary>
    public static SslProtocols EnabledProtocols => SslProtocols.Tls12 | SslProtocols.Tls13;

    /// <summary>The cipher suite policy, or <see langword="null"/> where the system's own list must be used.</summary>
    public static CipherSuitesPolicy? CipherPolicy
    {
        get
        {
            // Android fails every handshake that names a list, before the certificate is seen (ADR-091).
            if (OperatingSystem.IsWindows() || OperatingSystem.IsAndroid())
            {
                return null;
            }

            return new CipherSuitesPolicy([
                TlsCipherSuite.TLS_AES_256_GCM_SHA384,
                TlsCipherSuite.TLS_AES_128_GCM_SHA256,
                TlsCipherSuite.TLS_CHACHA20_POLY1305_SHA256,
                TlsCipherSuite.TLS_ECDHE_ECDSA_WITH_AES_256_GCM_SHA384,
                TlsCipherSuite.TLS_ECDHE_ECDSA_WITH_AES_128_GCM_SHA256,
                TlsCipherSuite.TLS_ECDHE_ECDSA_WITH_CHACHA20_POLY1305_SHA256,
                TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384,
                TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256,
                TlsCipherSuite.TLS_ECDHE_RSA_WITH_CHACHA20_POLY1305_SHA256,
            ]);
        }
    }

    /// <summary>Returns whether a negotiated protocol is TLS 1.2 or 1.3.</summary>
    /// <param name="protocol">The negotiated protocol.</param>
    /// <returns><see langword="true"/> for an allowed protocol.</returns>
    public static bool IsAcceptable(SslProtocols protocol) => protocol is SslProtocols.Tls12 or SslProtocols.Tls13;
}
