using System.Net;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using CryBits.Networking.Security;
using CryBits.Server.Accounts.Login;
using CryBits.Server.Options;
using Microsoft.Extensions.Time.Testing;

namespace CryBits.Server.Tests.Accounts.Login;

public sealed class LoginCertificateProfileTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Generated_certificate_has_the_documented_ecdsa_profile()
    {
        using var certificate = LoginCertificateProfile.GenerateSelfSigned(
            "127.0.0.1",
            Now,
            includeLoopbackNames: true
        );

        Assert.Null(LoginCertificateProfile.Validate(certificate, "127.0.0.1", Now, requireNotCa: true));
        Assert.Null(LoginCertificateProfile.Validate(certificate, "localhost", Now, requireNotCa: true));
        Assert.True(LoginCertificateProfile.HasServerAuthEku(certificate));
        Assert.True(LoginCertificateProfile.HasDigitalSignatureUsage(certificate));
        Assert.False(LoginCertificateProfile.IsCertificateAuthority(certificate));
        Assert.True(LoginCertificateProfile.HasAllowedKey(certificate));
        Assert.NotNull(certificate.GetECDsaPublicKey());
        Assert.Equal(256, certificate.GetECDsaPublicKey()!.KeySize);
        Assert.InRange(certificate.NotBefore.ToUniversalTime(), Now.AddMinutes(-6), Now.AddMinutes(-4));
        // The pin is the trust: an expiry would stop the server and make every player pin again.
        Assert.Equal(Now.AddYears(20), certificate.NotAfter.ToUniversalTime());
        var san = new X509SubjectAlternativeNameExtension(
            certificate
                .Extensions.OfType<X509Extension>()
                .First(extension => extension.Oid?.Value == "2.5.29.17")
                .RawData,
            critical: false
        );
        Assert.Contains(san.EnumerateIPAddresses(), address => address.Equals(IPAddress.Loopback));
        Assert.Contains(san.EnumerateDnsNames(), name => name == "localhost");

        var fingerprint = LoginCertificateProfile.Fingerprint(certificate);
        Assert.Equal(64, fingerprint.Length);
        Assert.Equal(fingerprint.ToLowerInvariant(), fingerprint);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(certificate.RawData)).ToLowerInvariant(), fingerprint);
        Assert.Contains(':', LoginCertificateProfile.Grouped(fingerprint));
    }

    [Fact]
    public void Validation_rejects_wrong_san_expired_not_yet_valid_and_ca_certificates()
    {
        using var certificate = LoginCertificateProfile.GenerateSelfSigned("game.example.org", Now, false);

        Assert.Contains(
            "SAN",
            LoginCertificateProfile.Validate(certificate, "other.example.org", Now, requireNotCa: true)!
        );
        Assert.Contains(
            "validity",
            LoginCertificateProfile.Validate(certificate, "game.example.org", Now.AddYears(21), true)!
        );
        Assert.Contains(
            "validity",
            LoginCertificateProfile.Validate(certificate, "game.example.org", Now.AddMinutes(-6), true)!
        );

        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=game.example.org", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(
            new X509EnhancedKeyUsageExtension([new Oid(LoginCertificateProfile.ServerAuthOid)], false)
        );
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("game.example.org");
        request.CertificateExtensions.Add(san.Build());
        using var ca = request.CreateSelfSigned(Now.AddDays(-1), Now.AddDays(10));

        Assert.False(LoginCertificateProfile.IsCertificateAuthority(certificate));
        Assert.Contains(
            "certificate authority",
            LoginCertificateProfile.Validate(ca, "game.example.org", Now, requireNotCa: true)!
        );
    }

    [Fact]
    public void Generated_mode_adds_loopback_san_names_only_when_asked()
    {
        using var loopback = LoginCertificateProfile.GenerateSelfSigned("game.example.org", Now, true);
        Assert.Null(LoginCertificateProfile.Validate(loopback, "localhost", Now, requireNotCa: true));
        Assert.Null(LoginCertificateProfile.Validate(loopback, "127.0.0.1", Now, requireNotCa: true));
        Assert.Null(LoginCertificateProfile.Validate(loopback, "::1", Now, requireNotCa: true));

        using var publicOnly = LoginCertificateProfile.GenerateSelfSigned("game.example.org", Now, false);
        Assert.NotNull(LoginCertificateProfile.Validate(publicOnly, "localhost", Now, requireNotCa: true));
    }

    [Fact]
    public void Provider_resolves_pinned_generates_owner_only_files_and_never_rotates_on_reload()
    {
        var directory = Directory.CreateTempSubdirectory("crybits-cert-");
        try
        {
            var network = new ServerNetworkOptions
            {
                ListenHost = "127.0.0.1",
                LoginHost = "127.0.0.1",
                LoginTls = new ServerLoginTlsOptions
                {
                    DataDirectory = Path.Combine(directory.FullName, "server-data"),
                },
            };
            var time = new FakeTimeProvider(Now);

            using var first = LoginCertificateProvider.Resolve(network, gameIsLoopback: true, time);
            Assert.Equal(LoginCertificateMode.Pinned, first.Mode);
            Assert.Equal(64, first.Fingerprint.Length);
            Assert.Equal("127.0.0.1", first.PublicLoginHost);

            var certPath = Path.Combine(network.LoginTls.DataDirectory, "login-cert.pem");
            var keyPath = Path.Combine(network.LoginTls.DataDirectory, "login-key.pem");
            Assert.True(File.Exists(certPath));
            Assert.True(File.Exists(keyPath));
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(keyPath));
                Assert.Equal(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                    File.GetUnixFileMode(network.LoginTls.DataDirectory)
                );
            }

            using var second = LoginCertificateProvider.Resolve(network, gameIsLoopback: true, time);
            Assert.Equal(first.Fingerprint, second.Fingerprint);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void Generated_certificate_files_are_restricted_to_the_current_user_on_windows()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), "Windows ACL test.");

        var directory = Directory.CreateTempSubdirectory("crybits-cert-acl-");
        try
        {
            var network = new ServerNetworkOptions
            {
                ListenHost = "127.0.0.1",
                LoginHost = "127.0.0.1",
                LoginTls = new ServerLoginTlsOptions
                {
                    DataDirectory = Path.Combine(directory.FullName, "server-data"),
                },
            };
            var user = WindowsIdentity.GetCurrent().User
                ?? throw new InvalidOperationException("The current Windows identity has no user SID.");

            using var material = LoginCertificateProvider.Resolve(
                network,
                gameIsLoopback: true,
                new FakeTimeProvider(Now)
            );

            AssertRestricted(new DirectoryInfo(network.LoginTls.DataDirectory).GetAccessControl(), user);
            AssertRestricted(
                new FileInfo(Path.Combine(network.LoginTls.DataDirectory, "login-key.pem")).GetAccessControl(),
                user
            );
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void Existing_certificate_directory_keeps_its_permissions_on_windows()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), "Windows ACL test.");
        var parent = Directory.CreateTempSubdirectory("crybits-cert-existing-");
        try
        {
            var existing = Path.Combine(parent.FullName, "server-data");
            Directory.CreateDirectory(existing);
            var before = SecurityDescriptor(existing);
            var network = new ServerNetworkOptions
            {
                ListenHost = "127.0.0.1",
                LoginHost = "127.0.0.1",
                LoginTls = new ServerLoginTlsOptions { DataDirectory = existing },
            };

            using var material = LoginCertificateProvider.Resolve(
                network,
                gameIsLoopback: true,
                new FakeTimeProvider(Now)
            );

            Assert.Equal(before, SecurityDescriptor(existing));
            AssertRestricted(
                new FileInfo(Path.Combine(existing, "login-key.pem")).GetAccessControl(),
                CurrentUserSid()
            );
        }
        finally
        {
            parent.Delete(recursive: true);
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string SecurityDescriptor(string directory) =>
        new DirectoryInfo(directory).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access);

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static SecurityIdentifier CurrentUserSid() =>
        WindowsIdentity.GetCurrent().User
        ?? throw new InvalidOperationException("The current Windows identity has no user SID.");

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void AssertRestricted(FileSystemSecurity security, SecurityIdentifier user)
    {
        Assert.True(security.AreAccessRulesProtected);
        FileSystemAccessRule[] rules =
        [
            .. security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>(),
        ];
        Assert.NotEmpty(rules);
        Assert.All(rules, rule => Assert.Equal(user, rule.IdentityReference));
    }

    [Fact]
    public void Ca_mode_without_a_certificate_fails_and_never_generates_one()
    {
        var network = new ServerNetworkOptions
        {
            LoginHost = "127.0.0.1",
            LoginTls = new ServerLoginTlsOptions
            {
                Mode = LoginCertificateMode.Ca,
                DataDirectory = Path.Combine(Path.GetTempPath(), "crybits-never-" + Path.GetRandomFileName()),
            },
        };

        Assert.Throws<InvalidOperationException>(() =>
            LoginCertificateProvider.Resolve(network, true, new FakeTimeProvider(Now))
        );
        Assert.False(Directory.Exists(network.LoginTls.DataDirectory));
    }

    [Fact]
    public void Group_readable_private_key_or_expired_supplied_certificate_is_refused()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var directory = Directory.CreateTempSubdirectory("crybits-keyperm-");
        try
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var request = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            request.CertificateExtensions.Add(
                new X509EnhancedKeyUsageExtension([new Oid(LoginCertificateProfile.ServerAuthOid)], false)
            );
            var san = new SubjectAlternativeNameBuilder();
            san.AddIpAddress(IPAddress.Loopback);
            request.CertificateExtensions.Add(san.Build());
            using var certificate = request.CreateSelfSigned(Now.AddHours(-1), Now.AddDays(10));

            var certPath = Path.Combine(directory.FullName, "cert.pem");
            var keyPath = Path.Combine(directory.FullName, "key.pem");
            File.WriteAllText(certPath, certificate.ExportCertificatePem());
            using (var privateKey = certificate.GetECDsaPrivateKey()!)
            {
                File.WriteAllText(keyPath, privateKey.ExportPkcs8PrivateKeyPem());
            }

            File.SetUnixFileMode(keyPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            var network = new ServerNetworkOptions
            {
                LoginHost = "127.0.0.1",
                LoginTls = new ServerLoginTlsOptions
                {
                    Mode = LoginCertificateMode.Pinned,
                    CertificatePath = certPath,
                    PrivateKeyPath = keyPath,
                },
            };
            using (var loaded = LoginCertificateProvider.Resolve(network, true, new FakeTimeProvider(Now)))
            {
                Assert.Equal(LoginCertificateMode.Pinned, loaded.Mode);
            }

            File.SetUnixFileMode(keyPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);
            Assert.Throws<InvalidOperationException>(() =>
                LoginCertificateProvider.Resolve(network, true, new FakeTimeProvider(Now))
            );

            // An expired supplied certificate is refused at startup.
            File.SetUnixFileMode(keyPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            Assert.Throws<InvalidOperationException>(() =>
                LoginCertificateProvider.Resolve(network, true, new FakeTimeProvider(Now.AddDays(30)))
            );
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
