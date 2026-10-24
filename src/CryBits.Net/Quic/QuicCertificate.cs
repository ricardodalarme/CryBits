using CryBits.Net.Abstractions;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace CryBits.Net.Quic;

/// <summary>
/// Loads the listener certificate and evaluates SHA-256 certificate pinning.
/// </summary>
/// <remarks>
/// <para>
/// A certificate is a trust decision, not a secret, but the password that protects its private key is a
/// secret. No method in this type puts a password, key material, or the configured file path into an
/// exception message.
/// </para>
/// <para>
/// Pinning compares the SHA-256 digest of the complete DER certificate with a fixed-time comparison, so
/// an attacker cannot learn the expected digest from timing.
/// </para>
/// <para>
/// A PEM file that contains the certificate and its private key is the preferred format on every
/// platform: the key stays in process memory and never enters an OS keystore. A PKCS#12 file still
/// works. On Windows and Linux it is loaded into an ephemeral key set. macOS rejects an ephemeral key
/// set for PKCS#12, so the loader imports an exportable key into the login keychain, re-materializes the
/// pair from in-memory PEM, and hands the ephemeral copy to the TLS handshake. The imported keychain
/// entry can outlive the process on macOS; preferring PEM avoids that entirely, and the difference is
/// documented rather than hidden.
/// </para>
/// </remarks>
public static class QuicCertificate
{
    private const int Sha256FingerprintCharacters = 64;
    private const int Sha1ThumbprintCharacters = 40;
    private const int Sha256ThumbprintCharacters = 64;

    /// <summary>Loads the server certificate configured in <paramref name="options"/>.</summary>
    /// <param name="options">The listener options that name the certificate.</param>
    /// <returns>A certificate whose private key is available for the TLS handshake.</returns>
    /// <exception cref="TransportException">
    /// The configured certificate cannot be loaded, has no private key, or cannot be found by thumbprint.
    /// The message never contains the password, key material, or file path.
    /// </exception>
    public static X509Certificate2 LoadServerCertificate(QuicTransportOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.ValidateForListener();

        return !string.IsNullOrWhiteSpace(options.CertificatePath)
            ? LoadFromFile(options)
            : LoadFromStore(options.CertificateThumbprint!);
    }

    /// <summary>Computes the SHA-256 fingerprint of a certificate.</summary>
    /// <param name="certificate">The certificate to fingerprint.</param>
    /// <returns>The uppercase hexadecimal digest of the DER certificate.</returns>
    public static string ComputeSha256Fingerprint(X509Certificate certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        return Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData()));
    }

    /// <summary>Returns whether a certificate matches a pinned SHA-256 fingerprint.</summary>
    /// <param name="certificate">The certificate presented by the peer.</param>
    /// <param name="pinnedFingerprint">The expected fingerprint, with optional separators.</param>
    /// <returns><see langword="true"/> when the digests are equal.</returns>
    /// <exception cref="ArgumentException"><paramref name="pinnedFingerprint"/> is not a SHA-256 digest.</exception>
    public static bool MatchesPinnedFingerprint(X509Certificate? certificate, string pinnedFingerprint)
    {
        if (!TryNormalizeSha256Fingerprint(pinnedFingerprint, out var normalized))
        {
            throw new ArgumentException(
                "The pinned fingerprint must be a 64-character hexadecimal SHA-256 value.",
                nameof(pinnedFingerprint));
        }

        if (certificate is null)
        {
            return false;
        }

        var actual = SHA256.HashData(certificate.GetRawCertData());
        var expected = Convert.FromHexString(normalized);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    /// <summary>Returns whether a remote certificate satisfies the configured validation policy.</summary>
    /// <param name="certificate">The certificate presented by the peer.</param>
    /// <param name="chainErrors">The errors the platform chain validator reported.</param>
    /// <param name="pinnedFingerprint">The configured pin, or <see langword="null"/> when only the chain is validated.</param>
    /// <returns><see langword="true"/> when the connection may proceed.</returns>
    /// <remarks>
    /// A pin is an explicit trust decision: when one is configured it is authoritative, which is what
    /// makes a self-signed deployment usable without installing a private CA. Without a pin the normal
    /// platform chain validation decides.
    /// </remarks>
    public static bool IsRemoteCertificateValid(
        X509Certificate? certificate,
        SslPolicyErrors chainErrors,
        string? pinnedFingerprint)
    {
        if (certificate is null)
        {
            return false;
        }

        return string.IsNullOrWhiteSpace(pinnedFingerprint)
            ? chainErrors == SslPolicyErrors.None
            : MatchesPinnedFingerprint(certificate, pinnedFingerprint);
    }

    /// <summary>Normalizes a SHA-256 fingerprint by removing separators and uppercasing the hex digits.</summary>
    /// <param name="value">The candidate fingerprint, or <see langword="null"/>.</param>
    /// <param name="normalized">The normalized digest when the value is valid.</param>
    /// <returns><see langword="true"/> when the value is a 64-character hexadecimal digest.</returns>
    public static bool TryNormalizeSha256Fingerprint(string? value, out string normalized) =>
        TryNormalizeHex(value, Sha256FingerprintCharacters, out normalized);

    /// <summary>Normalizes a certificate thumbprint by removing separators and uppercasing the hex digits.</summary>
    /// <param name="value">The candidate thumbprint, or <see langword="null"/>.</param>
    /// <param name="normalized">The normalized thumbprint when the value is valid.</param>
    /// <returns><see langword="true"/> for a 40- or 64-character hexadecimal value.</returns>
    public static bool TryNormalizeThumbprint(string? value, out string normalized)
    {
        if (TryNormalizeHex(value, Sha1ThumbprintCharacters, out normalized))
        {
            return true;
        }

        return TryNormalizeHex(value, Sha256ThumbprintCharacters, out normalized);
    }

    private static X509Certificate2 LoadFromFile(QuicTransportOptions options)
    {
        try
        {
            var certificate = LoadFromPemOrPkcs12(options);

            if (!certificate.HasPrivateKey)
            {
                certificate.Dispose();
                throw new TransportException(new TransportError(
                    TransportErrorCode.Unsupported,
                    "The configured server certificate does not contain a private key."));
            }

            return certificate;
        }
        catch (TransportException)
        {
            throw;
        }
        catch (Exception exception) when (exception is CryptographicException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            // The cause is deliberately not attached: a file-system or crypto message can contain the
            // configured path, and the path and password must never reach an exception or a log line.
            throw new TransportException(
                new TransportError(
                    TransportErrorCode.Unsupported,
                    "The configured server certificate could not be loaded."));
        }
    }

    /// <summary>
    /// Loads a certificate pair from PEM, or converts a PKCS#12 file into an in-memory pair on macOS.
    /// </summary>
    /// <remarks>
    /// The password and the path only ever reach this method: neither is copied into an exception.
    /// </remarks>
    private static X509Certificate2 LoadFromPemOrPkcs12(QuicTransportOptions options)
    {
        var path = options.CertificatePath!;
        var password = options.CertificatePassword;
        var hasPassword = !string.IsNullOrEmpty(password);

        if (IsPemFile(path))
        {
            return hasPassword
                ? X509Certificate2.CreateFromEncryptedPemFile(path, password!)
                : X509Certificate2.CreateFromPemFile(path);
        }

        // macOS rejects EphemeralKeySet for PKCS#12. Windows and Linux can keep the key off disk. The
        // macOS key is marked exportable so it can be re-materialized in process; the OS import itself
        // cannot be avoided through the public API.
        var keyStorageFlags = OperatingSystem.IsMacOS()
            ? X509KeyStorageFlags.DefaultKeySet | X509KeyStorageFlags.Exportable
            : X509KeyStorageFlags.EphemeralKeySet;

        var imported = X509CertificateLoader.LoadPkcs12FromFile(path, password, keyStorageFlags);

        if (!OperatingSystem.IsMacOS())
        {
            return imported;
        }

        // The macOS keychain import is a transient step: re-materialize the pair from PEM so the TLS
        // handshake uses an in-process key instead of one the keychain may not authorize for MsQuic.
        try
        {
            using (imported)
            {
                var certificatePem = imported.ExportCertificatePem();
                var keyPem = ExportPrivateKeyPem(imported);
                return X509Certificate2.CreateFromPem(certificatePem, keyPem);
            }
        }
        catch (Exception exception) when (exception is CryptographicException or InvalidOperationException)
        {
            throw new TransportException(
                new TransportError(
                    TransportErrorCode.Unsupported,
                    "The configured server certificate does not contain a usable private key."));
        }
    }

    private static string ExportPrivateKeyPem(X509Certificate2 certificate)
    {
        using var rsa = certificate.GetRSAPrivateKey();

        if (rsa is not null)
        {
            return rsa.ExportPkcs8PrivateKeyPem();
        }

        using var ecdsa = certificate.GetECDsaPrivateKey();

        if (ecdsa is not null)
        {
            return ecdsa.ExportPkcs8PrivateKeyPem();
        }

        throw new CryptographicException("The certificate private key algorithm is not supported.");
    }

    private static bool IsPemFile(string path)
    {
        using var reader = new StreamReader(path);
        return reader.ReadLine()?.StartsWith("-----BEGIN", StringComparison.Ordinal) == true;
    }

    private static X509Certificate2 LoadFromStore(string thumbprint)
    {
        if (!TryNormalizeThumbprint(thumbprint, out var normalized))
        {
            throw new ArgumentException(
                "The certificate thumbprint must be a 40- or 64-character hexadecimal value.",
                nameof(thumbprint));
        }

        foreach (var location in (ReadOnlySpan<StoreLocation>)[StoreLocation.CurrentUser, StoreLocation.LocalMachine])
        {
            using var store = new X509Store(StoreName.My, location);

            try
            {
                store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
            }
            catch (CryptographicException)
            {
                continue;
            }

            var matches = store.Certificates.Find(X509FindType.FindByThumbprint, normalized, validOnly: false);
            X509Certificate2? selected = null;

            foreach (var match in matches)
            {
                if (selected is null && match.HasPrivateKey)
                {
                    selected = match;
                }
                else
                {
                    match.Dispose();
                }
            }

            if (selected is not null)
            {
                return selected;
            }
        }

        throw new TransportException(new TransportError(
            TransportErrorCode.Unsupported,
            "No certificate with the configured thumbprint and a private key was found."));
    }

    private static bool TryNormalizeHex(string? value, int length, out string normalized)
    {
        normalized = string.Empty;

        if (string.IsNullOrWhiteSpace(value) || value.Length > 128)
        {
            return false;
        }

        Span<char> buffer = stackalloc char[value.Length];
        var count = 0;

        foreach (var character in value)
        {
            if (character is ':' or '-' || char.IsWhiteSpace(character))
            {
                continue;
            }

            if (!char.IsAsciiHexDigit(character))
            {
                return false;
            }

            buffer[count++] = char.ToUpperInvariant(character);
        }

        if (count != length)
        {
            return false;
        }

        normalized = new string(buffer[..count]);
        return true;
    }
}
