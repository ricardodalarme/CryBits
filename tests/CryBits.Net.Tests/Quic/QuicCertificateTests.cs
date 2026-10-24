using CryBits.Net.Abstractions;
using CryBits.Net.Quic;
using System.Net;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace CryBits.Net.Tests.Quic;

/// <summary>
/// Covers certificate loading, SHA-256 pinning, and the promise that no secret reaches an error string.
/// </summary>
public sealed class QuicCertificateTests
{
    [Fact]
    public void SelfSignedCertificate_LoadsFromPkcs12_WithItsPrivateKey()
    {
        using var material = QuicTestCertificate.Create();
        var options = ListenerOptions(material);

        using var certificate = QuicCertificate.LoadServerCertificate(options);

        Assert.True(certificate.HasPrivateKey);
    }

    [Fact]
    public void WrongPassword_ProducesAStructuredErrorWithoutTheSecret()
    {
        using var material = QuicTestCertificate.Create();
        var options = ListenerOptions(material, certificatePassword: "the-wrong-password");

        var exception = Assert.Throws<TransportException>(() => QuicCertificate.LoadServerCertificate(options));

        Assert.Equal(TransportErrorCode.Unsupported, exception.TransportErrorValue.Code);
        Assert.DoesNotContain("the-wrong-password", exception.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(material.Path, exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Fingerprint_IsUppercaseSha256Hex()
    {
        using var material = QuicTestCertificate.Create();

        Assert.Equal(64, material.Fingerprint.Length);
        Assert.True(material.Fingerprint.All(char.IsAsciiHexDigit));
        Assert.Equal(material.Fingerprint.ToUpperInvariant(), material.Fingerprint);
    }

    [Fact]
    public void PinnedFingerprint_MatchesTheCertificate()
    {
        using var material = QuicTestCertificate.Create();
        using var certificate = QuicCertificate.LoadServerCertificate(ListenerOptions(material));

        Assert.True(QuicCertificate.MatchesPinnedFingerprint(certificate, material.Fingerprint));
    }

    [Fact]
    public void SeparatorsInThePinnedFingerprint_AreIgnored()
    {
        using var material = QuicTestCertificate.Create();
        using var certificate = QuicCertificate.LoadServerCertificate(ListenerOptions(material));
        var separated = string.Join(
            ':',
            Enumerable.Range(0, material.Fingerprint.Length / 2)
                .Select(index => material.Fingerprint.Substring(index * 2, 2)));

        Assert.True(QuicCertificate.MatchesPinnedFingerprint(certificate, separated));
    }

    [Fact]
    public void DifferentFingerprint_DoesNotMatch()
    {
        using var material = QuicTestCertificate.Create();
        using var certificate = QuicCertificate.LoadServerCertificate(ListenerOptions(material));
        var wrong = new string('0', 64);

        Assert.False(QuicCertificate.MatchesPinnedFingerprint(certificate, wrong));
    }

    [Fact]
    public void MissingCertificate_DoesNotMatch()
    {
        Assert.False(QuicCertificate.MatchesPinnedFingerprint(null, new string('A', 64)));
    }

    [Fact]
    public void MalformedFingerprint_IsRejected()
    {
        using var material = QuicTestCertificate.Create();
        using var certificate = QuicCertificate.LoadServerCertificate(ListenerOptions(material));

        Assert.Throws<ArgumentException>(() => QuicCertificate.MatchesPinnedFingerprint(certificate, "abc"));
    }

    [Fact]
    public void PinnedCertificate_OverridesAnUntrustedChain()
    {
        using var material = QuicTestCertificate.Create();
        using var certificate = QuicCertificate.LoadServerCertificate(ListenerOptions(material));

        Assert.True(QuicCertificate.IsRemoteCertificateValid(
            certificate,
            SslPolicyErrors.RemoteCertificateChainErrors,
            material.Fingerprint));
    }

    [Fact]
    public void UntrustedChainWithoutPin_IsRejected()
    {
        using var material = QuicTestCertificate.Create();
        using var certificate = QuicCertificate.LoadServerCertificate(ListenerOptions(material));

        Assert.False(QuicCertificate.IsRemoteCertificateValid(
            certificate,
            SslPolicyErrors.RemoteCertificateChainErrors,
            pinnedFingerprint: null));
    }

    [Fact]
    public void TrustedChainWithoutPin_IsAccepted()
    {
        using var material = QuicTestCertificate.Create();
        using var certificate = QuicCertificate.LoadServerCertificate(ListenerOptions(material));

        Assert.True(QuicCertificate.IsRemoteCertificateValid(certificate, SslPolicyErrors.None, null));
    }

    [Fact]
    public void ThumbprintNormalization_AcceptsSha1AndSha256()
    {
        Assert.True(QuicCertificate.TryNormalizeThumbprint(new string('a', 40), out var sha1));
        Assert.Equal(new string('A', 40), sha1);

        Assert.True(QuicCertificate.TryNormalizeThumbprint(new string('b', 64), out var sha256));
        Assert.Equal(new string('B', 64), sha256);
    }

    [Theory]
    [InlineData("")]
    [InlineData("xyz")]
    [InlineData("AA:BB")]
    public void ThumbprintNormalization_RejectsMalformedValues(string value)
    {
        Assert.False(QuicCertificate.TryNormalizeThumbprint(value, out _));
    }

    [Fact]
    public void PemCertificate_LoadsItsPrivateKeyInProcess()
    {
        using var material = QuicTestCertificate.Create();

        using var certificate = QuicCertificate.LoadServerCertificate(PemOptions(material, encrypted: false));

        Assert.True(certificate.HasPrivateKey);
    }

    [Fact]
    public void EncryptedPemCertificate_LoadsWithItsPassword()
    {
        using var material = QuicTestCertificate.Create();

        using var certificate = QuicCertificate.LoadServerCertificate(PemOptions(material, encrypted: true));

        Assert.True(certificate.HasPrivateKey);
    }

    [Fact]
    public void EncryptedPemCertificate_WithTheWrongPassword_StaysSecretFree()
    {
        using var material = QuicTestCertificate.Create();
        var options = PemOptions(material, encrypted: true, password: "the-wrong-password");

        var exception = Assert.Throws<TransportException>(() => QuicCertificate.LoadServerCertificate(options));

        Assert.Equal(TransportErrorCode.Unsupported, exception.TransportErrorValue.Code);
        Assert.DoesNotContain("the-wrong-password", exception.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(material.EncryptedPemPath, exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void NonexistentCertificatePath_ProducesACleanError()
    {
        const string path = "/nonexistent/crybits/secret-location.pfx";
        const string password = "the-secret-password";
        var options = new QuicTransportOptions
        {
            ListenHost = "127.0.0.1",
            ListenPort = 0,
            CertificatePath = path,
            CertificatePassword = password,
        };

        var exception = Assert.Throws<TransportException>(() => QuicCertificate.LoadServerCertificate(options));

        Assert.Equal(TransportErrorCode.Unsupported, exception.TransportErrorValue.Code);
        Assert.DoesNotContain(path, exception.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(password, exception.ToString(), StringComparison.Ordinal);
    }

    private static QuicTransportOptions PemOptions(
        QuicTestCertificate material,
        bool encrypted,
        string? password = null) => new()
        {
            ListenHost = "127.0.0.1",
            ListenPort = 0,
            CertificatePath = encrypted ? material.EncryptedPemPath : material.PemPath,
            CertificatePassword = encrypted ? password ?? QuicTestCertificate.Password : null,
        };

    private static QuicTransportOptions ListenerOptions(
        QuicTestCertificate material,
        string certificatePassword = QuicTestCertificate.Password) => new()
        {
            ListenHost = "127.0.0.1",
            ListenPort = 0,
            CertificatePath = material.Path,
            CertificatePassword = certificatePassword,
            PinnedServerFingerprint = material.Fingerprint,
        };
}
