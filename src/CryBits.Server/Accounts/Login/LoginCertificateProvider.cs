using System.Net;
using System.Security.AccessControl;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using CryBits.Networking.Security;
using CryBits.Server.Options;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Accounts.Login;

/// <summary>Resolves, loads or generates the login listener's certificate.</summary>
/// <remarks>
/// The mode is resolved once at startup: an explicit <c>Ca</c> or <c>Pinned</c> value is used as-is;
/// when omitted, configured certificate files mean <c>Ca</c> and no files mean <c>Pinned</c>. A
/// <c>Ca</c> server never falls back to a generated certificate, and a <c>Pinned</c> server never
/// rotates by itself. The generated private key is written owner-only; failure to restrict it fails
/// startup.
/// </remarks>
public static class LoginCertificateProvider
{
    private const string CertificateFileName = "login-cert.pem";
    private const string PrivateKeyFileName = "login-key.pem";
    private static readonly TimeSpan ThirtyDays = TimeSpan.FromDays(30);
    private static readonly TimeSpan SevenDays = TimeSpan.FromDays(7);

    /// <summary>Resolves the certificate mode and loads or generates the certificate.</summary>
    /// <param name="network">The network options.</param>
    /// <param name="gameIsLoopback">Whether the game is loopback-only, so the generated SAN adds loopback names.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger, or <see langword="null"/> for no logging.</param>
    /// <returns>The certificate material with its resolved mode and fingerprint.</returns>
    /// <exception cref="InvalidOperationException">Validation or generation failed.</exception>
    public static LoginCertificateMaterial Resolve(
        ServerNetworkOptions network,
        bool gameIsLoopback,
        TimeProvider timeProvider,
        ILogger? logger = null
    )
    {
        ArgumentNullException.ThrowIfNull(network);
        ArgumentNullException.ThrowIfNull(timeProvider);

        var tls = network.LoginTls;
        var configured = tls.HasConfiguredCertificate;
        var mode = tls.Mode ?? (configured ? LoginCertificateMode.Ca : LoginCertificateMode.Pinned);
        var publicHost = ResolvePublicLoginHost(network)
            ?? throw new InvalidOperationException(
                "A public login host is required when the login listener binds a wildcard address."
            );

        logger?.LogInformation("Login TLS resolved to mode {LoginMode} for host {PublicLoginHost}.", mode, publicHost);

        var now = timeProvider.GetUtcNow().UtcDateTime;
        X509Certificate2 certificate;
        if (mode == LoginCertificateMode.Ca)
        {
            if (!configured)
            {
                throw new InvalidOperationException(
                    "Login TLS mode Ca requires a configured certificate; it never falls back to a generated certificate."
                );
            }

            certificate = LoadSupplied(tls);
        }
        else if (configured)
        {
            certificate = LoadSupplied(tls);
        }
        else
        {
            certificate = LoadOrGeneratePinned(
                tls,
                publicHost,
                gameIsLoopback && IsLoopbackHost(network.EffectiveLoginHost),
                now
            );
        }

        try
        {
            var profileError = LoginCertificateProfile.Validate(
                certificate,
                publicHost,
                now,
                requireNotCa: mode == LoginCertificateMode.Pinned
            );
            if (profileError is not null)
            {
                throw new InvalidOperationException(profileError);
            }

            var remaining = certificate.NotAfter.ToUniversalTime() - now;
            if (remaining <= SevenDays)
            {
                logger?.LogWarning(
                    "The login certificate expires within 7 days ({DaysRemaining} days); rotate it explicitly.",
                    Math.Max(0, (int)remaining.TotalDays)
                );
            }
            else if (remaining <= ThirtyDays)
            {
                logger?.LogWarning(
                    "The login certificate expires within 30 days ({DaysRemaining} days); plan its rotation.",
                    (int)remaining.TotalDays
                );
            }

            var fingerprint = LoginCertificateProfile.Fingerprint(certificate);
            if (mode == LoginCertificateMode.Pinned)
            {
                logger?.LogInformation("Login certificate pinned fingerprint (SHA-256): {Fingerprint}", fingerprint);
            }

            return new LoginCertificateMaterial(certificate, mode, fingerprint, publicHost);
        }
        catch
        {
            certificate.Dispose();
            throw;
        }
    }

    /// <summary>Returns the configured public login host, or <see langword="null"/> when it cannot be resolved.</summary>
    /// <param name="network">The network options.</param>
    /// <returns>The host name or IP literal.</returns>
    public static string? ResolvePublicLoginHost(ServerNetworkOptions network)
    {
        ArgumentNullException.ThrowIfNull(network);
        if (!string.IsNullOrWhiteSpace(network.LoginTls.PublicLoginHost))
        {
            return network.LoginTls.PublicLoginHost.Trim();
        }

        if (!string.IsNullOrWhiteSpace(network.PublicHost))
        {
            return network.PublicHost.Trim();
        }

        var host = network.EffectiveLoginHost;
        if (host is "0.0.0.0" or "::" or "::0" or "*" or "+")
        {
            return null;
        }

        return host;
    }

    /// <summary>Returns whether a host is a local loopback name or address.</summary>
    /// <param name="host">The host text.</param>
    /// <returns><see langword="true"/> for loopback.</returns>
    public static bool IsLoopbackHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address);
    }

    private static X509Certificate2 LoadSupplied(ServerLoginTlsOptions tls)
    {
        if (!string.IsNullOrWhiteSpace(tls.PfxPath))
        {
            if (!string.IsNullOrWhiteSpace(tls.CertificatePath) || !string.IsNullOrWhiteSpace(tls.PrivateKeyPath))
            {
                throw new InvalidOperationException(
                    "Configure either a PFX bundle or a PEM certificate and key, not both."
                );
            }

            return X509CertificateLoader.LoadPkcs12FromFile(
                tls.PfxPath,
                tls.PfxPassword,
                X509KeyStorageFlags.DefaultKeySet
            );
        }

        if (string.IsNullOrWhiteSpace(tls.CertificatePath) || string.IsNullOrWhiteSpace(tls.PrivateKeyPath))
        {
            throw new InvalidOperationException(
                "A supplied login certificate needs both a certificate path and a private key path, or a PFX path."
            );
        }

        if (!File.Exists(tls.CertificatePath))
        {
            throw new InvalidOperationException("The configured login certificate file does not exist.");
        }

        if (!File.Exists(tls.PrivateKeyPath))
        {
            throw new InvalidOperationException("The configured login private key file does not exist.");
        }

        if (!OperatingSystem.IsWindows())
        {
            EnsureOwnerOnlyFile(tls.PrivateKeyPath, "The login private key");
        }

        return NormalizeFromPem(X509Certificate2.CreateFromPemFile(tls.CertificatePath, tls.PrivateKeyPath));
    }

    private static X509Certificate2 LoadOrGeneratePinned(
        ServerLoginTlsOptions tls,
        string publicHost,
        bool includeLoopbackNames,
        DateTime now
    )
    {
        var directory = string.IsNullOrWhiteSpace(tls.DataDirectory) ? "server-data" : tls.DataDirectory;
        var certificatePath = Path.Combine(directory, CertificateFileName);
        var keyPath = Path.Combine(directory, PrivateKeyFileName);
        var hasCertificate = File.Exists(certificatePath);
        var hasKey = File.Exists(keyPath);

        if (hasCertificate != hasKey)
        {
            throw new InvalidOperationException(
                "The generated pinned certificate is incomplete; refusing to generate or serve a replacement silently."
            );
        }

        if (!hasCertificate && !hasKey)
        {
            EnsureOwnerOnlyDirectory(directory);
            using var generated = LoginCertificateProfile.GenerateSelfSigned(publicHost, now, includeLoopbackNames);

            var certificatePem = generated.ExportCertificatePem();
            string keyPem;
            using (
                var key = generated.GetECDsaPrivateKey()
                    ?? throw new InvalidOperationException("The generated certificate has no private key.")
            )
            {
                keyPem = key.ExportPkcs8PrivateKeyPem();
            }

            WriteOwnerOnlyNew(directory, certificatePath, certificatePem);
            try
            {
                WriteOwnerOnlyNew(directory, keyPath, keyPem);
            }
            catch
            {
                File.Delete(certificatePath);
                throw;
            }
        }

        EnsureOwnerOnlyDirectory(directory);
        EnsureOwnerOnlyFile(keyPath, "The generated login private key");
        return NormalizeFromPem(X509Certificate2.CreateFromPemFile(certificatePath, keyPath));
    }

    private static X509Certificate2 NormalizeFromPem(X509Certificate2 certificate)
    {
        if (OperatingSystem.IsLinux())
        {
            return certificate;
        }

        // A key read from PEM is ephemeral: the Windows TLS stack refuses to serve with one and macOS
        // needs a key-chain-backed one. Importing the pair again puts the key in the platform store.
        var bundle = certificate.Export(X509ContentType.Pkcs12);
        certificate.Dispose();
        return X509CertificateLoader.LoadPkcs12(bundle, null, X509KeyStorageFlags.DefaultKeySet);
    }

    private static void EnsureOwnerOnlyDirectory(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            var info = new DirectoryInfo(directory);
            if (info.Exists)
            {
                // An existing directory (such as the single-player temp folder) keeps its permissions.
                return;
            }

            if (info.Parent is { Exists: false } parent)
            {
                Directory.CreateDirectory(parent.FullName);
            }

            info.Create(OwnerOnlyDirectorySecurity());
            return;
        }

        if (!Directory.Exists(directory))
        {
            Directory.CreateDirectory(
                directory,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            );
        }

        var mode = File.GetUnixFileMode(directory);
        var groupOrOther =
            UnixFileMode.GroupRead
            | UnixFileMode.GroupWrite
            | UnixFileMode.GroupExecute
            | UnixFileMode.OtherRead
            | UnixFileMode.OtherWrite
            | UnixFileMode.OtherExecute;
        if ((mode & groupOrOther) != 0)
        {
            throw new InvalidOperationException(
                "The login certificate directory is accessible by other users; restrict it to the owner (0700)."
            );
        }
    }

    private static void EnsureOwnerOnlyFile(string path, string description)
    {
        if (OperatingSystem.IsWindows())
        {
            RestrictFileToCurrentUser(path);
            return;
        }

        var mode = File.GetUnixFileMode(path);
        var groupOrOther =
            UnixFileMode.GroupRead
            | UnixFileMode.GroupWrite
            | UnixFileMode.GroupExecute
            | UnixFileMode.OtherRead
            | UnixFileMode.OtherWrite
            | UnixFileMode.OtherExecute;
        if ((mode & groupOrOther) != 0)
        {
            throw new InvalidOperationException(
                $"{description} is accessible by other users; restrict it to the owner (0600) without printing its contents."
            );
        }
    }

    private static void WriteOwnerOnlyNew(string directory, string path, string contents)
    {
        EnsureOwnerOnlyDirectory(directory);
        if (OperatingSystem.IsWindows())
        {
            using var stream = new FileInfo(path).Create(
                FileMode.CreateNew,
                FileSystemRights.Write,
                FileShare.None,
                4096,
                FileOptions.None,
                OwnerOnlyFileSecurity()
            );
            using var writer = new StreamWriter(stream);
            writer.Write(contents);
            writer.Flush();
            return;
        }

        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
        };
        using (var stream = new FileStream(path, options))
        using (var writer = new StreamWriter(stream))
        {
            writer.Write(contents);
            writer.Flush();
        }

        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static DirectorySecurity OwnerOnlyDirectorySecurity()
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(
            new FileSystemAccessRule(
                CurrentUserSid(),
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow
            )
        );
        return security;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static FileSecurity OwnerOnlyFileSecurity()
    {
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(
            new FileSystemAccessRule(CurrentUserSid(), FileSystemRights.FullControl, AccessControlType.Allow)
        );
        return security;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void RestrictFileToCurrentUser(string path) =>
        new FileInfo(path).SetAccessControl(OwnerOnlyFileSecurity());

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static SecurityIdentifier CurrentUserSid() =>
        WindowsIdentity.GetCurrent().User
        ?? throw new InvalidOperationException("The current Windows identity has no user SID.");
}
