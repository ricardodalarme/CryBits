using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace CryBits.Networking.Security;

/// <summary>The login listener's certificate mode.</summary>
public enum LoginCertificateMode
{
    /// <summary>A CA-issued certificate validated by the client's normal trust store and hostname.</summary>
    Ca = 1,

    /// <summary>A self-signed certificate the client matches by an owner-provided SHA-256 fingerprint.</summary>
    Pinned = 2,
}

/// <summary>One loaded login certificate with the mode and fingerprint the server prints.</summary>
/// <param name="Certificate">The certificate and private key used by the TLS listener.</param>
/// <param name="Mode">The resolved certificate mode.</param>
/// <param name="Fingerprint">The 64 lower-case hex SHA-256 digest of the leaf DER bytes.</param>
/// <param name="PublicLoginHost">The public login host the certificate must name.</param>
public sealed record LoginCertificateMaterial(
    X509Certificate2 Certificate,
    LoginCertificateMode Mode,
    string Fingerprint,
    string PublicLoginHost) : IDisposable
{
    /// <summary>Disposes the certificate and its private key.</summary>
    public void Dispose() => Certificate.Dispose();
}

/// <summary>Fingerprint, profile validation and generation for login certificates.</summary>
public static class LoginCertificateProfile
{
    /// <summary>The server authentication extended key usage OID.</summary>
    public const string ServerAuthOid = "1.3.6.1.5.5.7.3.1";

    /// <summary>Computes the 64 lower-case hex SHA-256 fingerprint of a certificate's DER bytes.</summary>
    /// <param name="certificate">The certificate.</param>
    /// <returns>The fingerprint.</returns>
    public static string Fingerprint(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        return Convert.ToHexString(SHA256.HashData(certificate.RawData)).ToLowerInvariant();
    }

    /// <summary>Validates the leaf profile required in both certificate modes.</summary>
    /// <param name="certificate">The server leaf certificate.</param>
    /// <param name="publicLoginHost">The public DNS name or IP literal the SAN must match.</param>
    /// <param name="utcNow">The current UTC time.</param>
    /// <param name="requireNotCa">Whether basic constraints must declare <c>CA=false</c>.</param>
    /// <returns>A stable failure message, or <see langword="null"/> when valid.</returns>
    public static string? Validate(
        X509Certificate2 certificate,
        string publicLoginHost,
        DateTime utcNow,
        bool requireNotCa)
    {
        ArgumentNullException.ThrowIfNull(certificate);

        if (string.IsNullOrWhiteSpace(publicLoginHost))
        {
            return "A public login host is required for the certificate profile.";
        }

        if (utcNow < certificate.NotBefore.ToUniversalTime()
            || utcNow > certificate.NotAfter.ToUniversalTime())
        {
            return "The login certificate is outside its validity window.";
        }

        if (!HasServerAuthEku(certificate))
        {
            return "The login certificate lacks the serverAuth extended key usage.";
        }

        if (!HasDigitalSignatureUsage(certificate))
        {
            return "The login certificate lacks the digitalSignature key usage.";
        }

        if (requireNotCa && IsCertificateAuthority(certificate))
        {
            return "The login certificate must not be a certificate authority.";
        }

        if (!HasAllowedKey(certificate))
        {
            return "The login certificate key must be ECDSA P-256/P-384 or RSA of at least 2048 bits.";
        }

        if (!MatchesSan(certificate, publicLoginHost))
        {
            return "The login certificate SAN does not name the configured public login host.";
        }

        return null;
    }

    /// <summary>Returns whether the certificate carries the serverAuth EKU.</summary>
    /// <param name="certificate">The certificate to inspect.</param>
    /// <returns><see langword="true"/> when the OID is present.</returns>
    public static bool HasServerAuthEku(X509Certificate2 certificate)
    {
        X509Extension? extension = certificate.Extensions
            .FirstOrDefault(static candidate => string.Equals(candidate.Oid?.Value, "2.5.29.37", StringComparison.Ordinal));
        if (extension is null)
        {
            return false;
        }

        try
        {
            var parsed = new X509EnhancedKeyUsageExtension(extension, extension.Critical);
            return parsed.EnhancedKeyUsages.Cast<Oid>().Any(static oid =>
                string.Equals(oid.Value, ServerAuthOid, StringComparison.Ordinal));
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    /// <summary>Returns whether the certificate carries the digitalSignature key usage.</summary>
    /// <param name="certificate">The certificate to inspect.</param>
    /// <returns><see langword="true"/> when digitalSignature is asserted.</returns>
    public static bool HasDigitalSignatureUsage(X509Certificate2 certificate)
    {
        X509Extension? extension = certificate.Extensions
            .FirstOrDefault(static candidate => string.Equals(candidate.Oid?.Value, "2.5.29.15", StringComparison.Ordinal));
        if (extension is null)
        {
            return false;
        }

        try
        {
            var parsed = new X509KeyUsageExtension(extension, extension.Critical);
            return (parsed.KeyUsages & X509KeyUsageFlags.DigitalSignature) != 0;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    /// <summary>Returns whether the certificate is a CA.</summary>
    /// <param name="certificate">The certificate to inspect.</param>
    /// <returns><see langword="true"/> when basic constraints declare a CA.</returns>
    public static bool IsCertificateAuthority(X509Certificate2 certificate)
    {
        X509Extension? extension = certificate.Extensions
            .FirstOrDefault(static candidate => string.Equals(candidate.Oid?.Value, "2.5.29.19", StringComparison.Ordinal));
        if (extension is null)
        {
            return false;
        }

        try
        {
            var parsed = new X509BasicConstraintsExtension(extension, extension.Critical);
            return parsed.CertificateAuthority;
        }
        catch (CryptographicException)
        {
            return true;
        }
    }

    /// <summary>Returns whether the certificate public key is an allowed server key type.</summary>
    /// <param name="certificate">The certificate to inspect.</param>
    /// <returns><see langword="true"/> for ECDSA P-256/P-384 or RSA 2048+.</returns>
    public static bool HasAllowedKey(X509Certificate2 certificate)
    {
        using ECDsa? ecdsa = certificate.GetECDsaPublicKey();
        if (ecdsa is not null)
        {
            return ecdsa.KeySize is 256 or 384;
        }

        using RSA? rsa = certificate.GetRSAPublicKey();
        return rsa is not null && rsa.KeySize >= 2048;
    }

    /// <summary>Returns whether the certificate SAN contains the canonical public login host.</summary>
    /// <param name="certificate">The certificate to inspect.</param>
    /// <param name="publicLoginHost">The public DNS name or IP literal.</param>
    /// <returns><see langword="true"/> when a matching SAN entry exists.</returns>
    public static bool MatchesSan(X509Certificate2 certificate, string publicLoginHost)
    {
        string host = publicLoginHost.Trim().TrimEnd('.').ToLowerInvariant();
        X509Extension? extension = certificate.Extensions
            .FirstOrDefault(static candidate => string.Equals(candidate.Oid?.Value, "2.5.29.17", StringComparison.Ordinal));
        if (extension is null)
        {
            return false;
        }

        try
        {
            var san = new X509SubjectAlternativeNameExtension(extension.RawData, extension.Critical);
            if (IPAddress.TryParse(host, out var expectedIp))
            {
                byte[] expectedBytes = expectedIp.GetAddressBytes();
                foreach (IPAddress address in san.EnumerateIPAddresses())
                {
                    if (address.GetAddressBytes().AsSpan().SequenceEqual(expectedBytes))
                    {
                        return true;
                    }
                }

                return false;
            }

            foreach (string dns in san.EnumerateDnsNames())
            {
                if (string.Equals(dns.TrimEnd('.'), host, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    /// <summary>Generates a self-signed ECDSA P-256 login certificate matching the generated profile.</summary>
    /// <param name="publicLoginHost">The public login host name or IP literal.</param>
    /// <param name="utcNow">The generation UTC time.</param>
    /// <param name="includeLoopbackNames">Whether to also include localhost, 127.0.0.1 and ::1.</param>
    /// <returns>The certificate with its private key.</returns>
    public static X509Certificate2 GenerateSelfSigned(
        string publicLoginHost,
        DateTime utcNow,
        bool includeLoopbackNames)
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest(
            "CN=" + publicLoginHost,
            key,
            HashAlgorithmName.SHA256);

        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, critical: true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        var eku = new OidCollection { new Oid(ServerAuthOid) };
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(eku, critical: false));

        var san = new SubjectAlternativeNameBuilder();
        if (IPAddress.TryParse(publicLoginHost, out var ip))
        {
            san.AddIpAddress(ip);
        }
        else
        {
            san.AddDnsName(publicLoginHost);
        }

        if (includeLoopbackNames)
        {
            bool publicIsLoopbackV4 = ip is not null && ip.Equals(IPAddress.Loopback);
            bool publicIsLoopbackV6 = ip is not null && ip.Equals(IPAddress.IPv6Loopback);
            if (!string.Equals(publicLoginHost, "localhost", StringComparison.OrdinalIgnoreCase))
            {
                san.AddDnsName("localhost");
            }

            if (!publicIsLoopbackV4)
            {
                san.AddIpAddress(IPAddress.Loopback);
            }

            if (!publicIsLoopbackV6)
            {
                san.AddIpAddress(IPAddress.IPv6Loopback);
            }
        }

        request.CertificateExtensions.Add(san.Build());

        DateTime notBefore = utcNow.AddMinutes(-5);
        DateTime notAfter = utcNow.AddDays(365);
        if (notAfter - utcNow > TimeSpan.FromDays(397))
        {
            notAfter = utcNow.AddDays(397);
        }

        return request.CreateSelfSigned(notBefore, notAfter);
    }

    /// <summary>Formats a fingerprint for reading without changing the stored 64 hex digits.</summary>
    /// <param name="fingerprint">The lower-case hex fingerprint.</param>
    /// <returns>The grouped display text.</returns>
    public static string Grouped(string fingerprint)
    {
        ArgumentNullException.ThrowIfNull(fingerprint);
        var builder = new StringBuilder(fingerprint.Length + fingerprint.Length / 4);
        for (var index = 0; index < fingerprint.Length; index++)
        {
            if (index > 0 && index % 4 == 0)
            {
                builder.Append(':');
            }

            builder.Append(char.ToLowerInvariant(fingerprint[index]));
        }

        return builder.ToString();
    }
}
