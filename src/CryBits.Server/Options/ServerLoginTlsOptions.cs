using CryBits.Networking.Security;

namespace CryBits.Server.Options;

/// <summary>The login endpoint's TLS certificate configuration.</summary>
public sealed record ServerLoginTlsOptions
{
    /// <summary>
    /// The explicit certificate mode, or <see langword="null"/> to resolve it once at startup:
    /// <see cref="LoginCertificateMode.Ca"/> when certificate files are configured, otherwise
    /// <see cref="LoginCertificateMode.Pinned"/>.
    /// </summary>
    public LoginCertificateMode? Mode { get; init; }

    /// <summary>A PEM certificate path supplied by the owner, or blank.</summary>
    public string CertificatePath { get; init; } = string.Empty;

    /// <summary>The PEM private key path matching <see cref="CertificatePath"/>, or blank.</summary>
    public string PrivateKeyPath { get; init; } = string.Empty;

    /// <summary>A PFX/PKCS#12 bundle path supplied by the owner, or blank.</summary>
    public string PfxPath { get; init; } = string.Empty;

    /// <summary>The PFX password, or blank when the bundle has none.</summary>
    public string PfxPassword { get; init; } = string.Empty;

    /// <summary>Where a generated pinned certificate and key live. Defaults to <c>server-data</c>.</summary>
    public string DataDirectory { get; init; } = "server-data";

    /// <summary>
    /// The public login host name or IP literal used in the certificate SAN and validity checks. Defaults
    /// to the configured login host when that is not a wildcard bind address.
    /// </summary>
    public string PublicLoginHost { get; init; } = string.Empty;

    /// <summary>Returns whether any owner-supplied certificate location is configured.</summary>
    public bool HasConfiguredCertificate =>
        !string.IsNullOrWhiteSpace(CertificatePath)
        || !string.IsNullOrWhiteSpace(PrivateKeyPath)
        || !string.IsNullOrWhiteSpace(PfxPath);
}
