using CryBits.Net.Quic;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace CryBits.Net.Tests.Quic;

/// <summary>
/// A self-signed server certificate written to temporary PKCS#12 and PEM files for the integration tests.
/// </summary>
internal sealed class QuicTestCertificate : IDisposable
{
    /// <summary>The password that protects the temporary PFX and encrypted PEM files.</summary>
    public const string Password = "crybits-test-certificate";

    private QuicTestCertificate(string path, string pemPath, string encryptedPemPath, string fingerprint)
    {
        Path = path;
        PemPath = pemPath;
        EncryptedPemPath = encryptedPemPath;
        Fingerprint = fingerprint;
    }

    /// <summary>The path of the temporary PKCS#12 file.</summary>
    public string Path { get; }

    /// <summary>The path of the temporary PEM file holding the certificate and its unencrypted key.</summary>
    public string PemPath { get; }

    /// <summary>The path of the temporary PEM file holding the certificate and an encrypted key.</summary>
    public string EncryptedPemPath { get; }

    /// <summary>The SHA-256 fingerprint of the generated certificate.</summary>
    public string Fingerprint { get; }

    /// <summary>Generates a self-signed certificate for <c>localhost</c> and <c>127.0.0.1</c>.</summary>
    /// <returns>The temporary certificate data. Dispose it to delete the files.</returns>
    public static QuicTestCertificate Create()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=localhost",
            key,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);

        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(
                X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
                critical: false));
        request.CertificateExtensions.Add(
            new X509EnhancedKeyUsageExtension(
                new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") },
                critical: false));

        using var certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddDays(30));

        var directory = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "crybits-quic-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        var path = System.IO.Path.Combine(directory, "server.pfx");
        File.WriteAllBytes(path, certificate.Export(X509ContentType.Pfx, Password));

        var certificatePem = certificate.ExportCertificatePem();
        var unencryptedPath = System.IO.Path.Combine(directory, "server.pem");
        File.WriteAllText(
            unencryptedPath,
            certificatePem + Environment.NewLine + key.ExportPkcs8PrivateKeyPem() + Environment.NewLine);

        var encryptedPath = System.IO.Path.Combine(directory, "server-encrypted.pem");
        File.WriteAllText(
            encryptedPath,
            certificatePem + Environment.NewLine +
            key.ExportEncryptedPkcs8PrivateKeyPem(
                Password,
                new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 100_000)) +
            Environment.NewLine);

        return new QuicTestCertificate(
            path,
            unencryptedPath,
            encryptedPath,
            QuicCertificate.ComputeSha256Fingerprint(certificate));
    }

    /// <summary>Deletes the temporary certificate files and their directory.</summary>
    public void Dispose()
    {
        try
        {
            var directory = System.IO.Path.GetDirectoryName(Path);

            if (directory is not null && Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (IOException)
        {
            // A locked temporary file is not a test failure.
        }
        catch (UnauthorizedAccessException)
        {
            // A locked temporary file is not a test failure.
        }
    }
}
