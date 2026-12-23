using CryBits.Server.Auth;
using CryBits.Networking.Security;
using CryBits.Server.Login;
using Microsoft.Extensions.Options;

namespace CryBits.Server.Options;

/// <summary>
/// Validates <see cref="ServerOptions"/> at startup.
/// </summary>
/// <remarks>
/// Validation is a composition-root concern: an invalid rate, capacity, endpoint, or connection string
/// fails startup with a stable message instead of surfacing as a runtime fault. Secrets are never echoed.
/// </remarks>
public sealed class ServerOptionsValidator : IValidateOptions<ServerOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        ValidateRate(failures, nameof(ServerOptions.TickRate), options.TickRate);
        ValidateRate(failures, nameof(ServerOptions.SnapshotRate), options.SnapshotRate);

        if (options.MaxSessions <= 0)
        {
            failures.Add($"{nameof(ServerOptions.MaxSessions)} must be greater than zero.");
        }

        if (options.InterestRadiusChunks is < 0 or > ServerOptions.MaxInterestRadiusChunks)
        {
            failures.Add(
                $"{nameof(ServerOptions.InterestRadiusChunks)} must be between 0 and {ServerOptions.MaxInterestRadiusChunks}.");
        }

        if (options.SessionInboxCapacity <= 0)
        {
            failures.Add($"{nameof(ServerOptions.SessionInboxCapacity)} must be greater than zero.");
        }

        if (options.ShutdownTimeoutSeconds <= 0)
        {
            failures.Add($"{nameof(ServerOptions.ShutdownTimeoutSeconds)} must be greater than zero.");
        }

        if (options.Persistence.Provider != ServerPersistenceProvider.Sqlite &&
            string.IsNullOrWhiteSpace(options.ConnectionString) &&
            string.IsNullOrWhiteSpace(options.Persistence.ConnectionString))
        {
            failures.Add("A database connection string must be configured.");
        }

        ValidateNetwork(failures, options.Network);
        ValidatePersistence(failures, options.Persistence);
        ValidateBackup(failures, options.Backup);
        ValidateTimeouts(failures, options.SessionTimeouts);
        ValidatePasswordHashing(failures, options.PasswordHashing);
        ValidateZones(failures, options.ZoneIds);

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

    /// <summary>Validates the configured zone identities.</summary>
    /// <param name="failures">The failure list to append to.</param>
    /// <param name="zones">The configured identities, or <see langword="null"/> when unset.</param>
    /// <remarks>
    /// An empty list is valid: the composed layout then serves the zones the loaded game's maps name, or its
    /// default zone when no map names one. A non-empty list has to be a
    /// set of distinct non-empty GUIDs, because each entry becomes a simulated zone and its identity is what a
    /// character's saved zone is matched against.
    /// </remarks>
    private static void ValidateZones(List<string> failures, string[]? zones)
    {
        if (zones is null || zones.Length == 0)
        {
            return;
        }

        var seen = new HashSet<Guid>(zones.Length);

        for (var index = 0; index < zones.Length; index++)
        {
            if (!Guid.TryParse(zones[index], out var parsed) || parsed == Guid.Empty)
            {
                failures.Add($"{nameof(ServerOptions.ZoneIds)}[{index}] must be a non-empty GUID.");
                continue;
            }

            if (!seen.Add(parsed))
            {
                failures.Add($"{nameof(ServerOptions.ZoneIds)}[{index}] repeats the zone {parsed}; a zone can be declared once.");
            }
        }
    }

    private static void ValidateRate(List<string> failures, string name, int value)
    {
        if (value is < ServerOptions.MinRate or > ServerOptions.MaxRate)
        {
            failures.Add($"{name} must be between {ServerOptions.MinRate} and {ServerOptions.MaxRate} hertz.");
        }
    }

    private static void ValidateNetwork(List<string> failures, ServerNetworkOptions network)
    {
        ArgumentNullException.ThrowIfNull(network);

        if (string.IsNullOrWhiteSpace(network.ListenHost))
        {
            failures.Add($"{nameof(ServerNetworkOptions.ListenHost)} must not be blank.");
        }

        if (network.ListenPort is < 0 or > 65_535)
        {
            failures.Add($"{nameof(ServerNetworkOptions.ListenPort)} must be between 0 and 65535.");
        }

        if (string.IsNullOrWhiteSpace(network.LoginHost))
        {
            failures.Add($"{nameof(ServerNetworkOptions.LoginHost)} must not be blank.");
        }

        if (network.LoginPort is < 0 or > 65_535)
        {
            failures.Add($"{nameof(ServerNetworkOptions.LoginPort)} must be between 0 and 65535.");
        }

        if (network.ConnectTokenLifetimeSeconds is < 5 or > 300)
        {
            failures.Add($"{nameof(ServerNetworkOptions.ConnectTokenLifetimeSeconds)} must be between 5 and 300 seconds.");
        }

        if (network.MaxPendingSecureHandshakes <= 0)
        {
            failures.Add($"{nameof(ServerNetworkOptions.MaxPendingSecureHandshakes)} must be positive.");
        }

        if (network.MaxPendingSecureHandshakesPerAddress <= 0)
        {
            failures.Add($"{nameof(ServerNetworkOptions.MaxPendingSecureHandshakesPerAddress)} must be positive.");
        }

        if (network.MaxTokenHistory <= 0)
        {
            failures.Add($"{nameof(ServerNetworkOptions.MaxTokenHistory)} must be positive.");
        }

        if (network.MaxPendingTokensPerAccount <= 0)
        {
            failures.Add($"{nameof(ServerNetworkOptions.MaxPendingTokensPerAccount)} must be positive.");
        }

        if (network.MaxConcurrentLoginConnections <= 0)
        {
            failures.Add($"{nameof(ServerNetworkOptions.MaxConcurrentLoginConnections)} must be positive.");
        }

        if (network.LoginHandshakeTimeoutSeconds <= 0)
        {
            failures.Add($"{nameof(ServerNetworkOptions.LoginHandshakeTimeoutSeconds)} must be positive.");
        }

        if (network.LoginRequestTimeoutSeconds <= 0)
        {
            failures.Add($"{nameof(ServerNetworkOptions.LoginRequestTimeoutSeconds)} must be positive.");
        }

        if (network.MaxLoginConnectionsPerAddressPerMinute <= 0
            || network.MaxTokenIssuancesPerAccountPerMinute <= 0
            || network.MaxTokenIssuancesPerAddressPerMinute <= 0)
        {
            failures.Add("Login and token issuance rate limits must be positive.");
        }

        ValidateLoginTls(failures, network);
        ValidatePublicEndpoints(failures, network);
    }

    private static void ValidateLoginTls(List<string> failures, ServerNetworkOptions network)
    {
        ServerLoginTlsOptions tls = network.LoginTls;
        if (tls.Mode is { } mode && mode is not (LoginCertificateMode.Ca or LoginCertificateMode.Pinned))
        {
            failures.Add($"{nameof(ServerLoginTlsOptions.Mode)} must be Ca or Pinned.");
        }

        if (tls.Mode == LoginCertificateMode.Ca && !tls.HasConfiguredCertificate)
        {
            failures.Add("Login TLS mode Ca requires a configured certificate; it never generates one.");
        }

        bool hasPml = !string.IsNullOrWhiteSpace(tls.PfxPath);
        bool hasCertificate = !string.IsNullOrWhiteSpace(tls.CertificatePath);
        bool hasKey = !string.IsNullOrWhiteSpace(tls.PrivateKeyPath);
        if (hasPml && (hasCertificate || hasKey))
        {
            failures.Add("Configure either LoginTls:PfxPath or the PEM certificate and key paths, not both.");
        }

        if (hasCertificate != hasKey && !hasPml)
        {
            failures.Add("LoginTls requires both CertificatePath and PrivateKeyPath when using PEM files.");
        }

        if (!network.LoginTls.Enabled && !network.AllowLoopbackTrusted)
        {
            failures.Add("A server without the loopback trusted path must keep the TLS login endpoint enabled.");
        }

        if (network.AllowLoopbackTrusted)
        {
            if (!LoginCertificateProvider.IsLoopbackHost(network.ListenHost)
                || (network.LoginTls.Enabled && !LoginCertificateProvider.IsLoopbackHost(network.LoginHost)))
            {
                failures.Add(
                    "AllowLoopbackTrusted requires both the game and login listeners to bind loopback addresses.");
            }
        }

        if (network.LoginTls.Enabled && LoginCertificateProvider.ResolvePublicLoginHost(network) is null)
        {
            failures.Add(
                $"{nameof(ServerLoginTlsOptions.PublicLoginHost)} is required when the login listener binds a wildcard address.");
        }
    }

    private static void ValidatePublicEndpoints(List<string> failures, ServerNetworkOptions network)
    {
        string gameHost = string.IsNullOrWhiteSpace(network.PublicGameHost)
            ? network.ListenHost
            : network.PublicGameHost.Trim();
        if (string.IsNullOrWhiteSpace(gameHost) || IsWildcardHost(gameHost))
        {
            failures.Add(
                $"{nameof(ServerNetworkOptions.PublicGameHost)} is required when the game listener binds a wildcard address.");
        }
        else if (!IsValidHostSyntax(gameHost) || gameHost.Contains(':', StringComparison.Ordinal) && !gameHost.Contains("::", StringComparison.Ordinal) && !gameHost.StartsWith('['))
        {
            failures.Add($"{nameof(ServerNetworkOptions.PublicGameHost)} must be a DNS name or IP literal.");
        }

        if (network.PublicGamePort is < 0 or > 65_535)
        {
            failures.Add($"{nameof(ServerNetworkOptions.PublicGamePort)} must be between 0 and 65535.");
        }
    }

    private static bool IsWildcardHost(string host) =>
        host is "0.0.0.0" or "::" or "::0" or "*" or "+";

    private static bool IsValidHostSyntax(string host)
    {
        if (System.Net.IPAddress.TryParse(host, out _))
        {
            return true;
        }

        if (host.Length > 253 || host.StartsWith('-') || host.EndsWith('-') || host.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (char character in host)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not '-' and not '.')
            {
                return false;
            }
        }

        return true;
    }

    private static void ValidatePersistence(List<string> failures, ServerPersistenceOptions persistence)
    {
        ArgumentNullException.ThrowIfNull(persistence);

        if (!Enum.IsDefined(persistence.Provider))
        {
            failures.Add($"{nameof(ServerPersistenceOptions.Provider)} is not a recognized provider.");
        }

        if (persistence.SnapshotQueueCapacity <= 0)
        {
            failures.Add($"{nameof(ServerPersistenceOptions.SnapshotQueueCapacity)} must be greater than zero.");
        }

        if (persistence.MaxConcurrentSaves <= 0)
        {
            failures.Add($"{nameof(ServerPersistenceOptions.MaxConcurrentSaves)} must be greater than zero.");
        }

        if (persistence.SnapshotDebounceSeconds < 0)
        {
            failures.Add($"{nameof(ServerPersistenceOptions.SnapshotDebounceSeconds)} must not be negative.");
        }

        if (persistence.FlushTimeoutSeconds <= 0)
        {
            failures.Add($"{nameof(ServerPersistenceOptions.FlushTimeoutSeconds)} must be greater than zero.");
        }
    }

    private static void ValidateBackup(List<string> failures, ServerBackupOptions backup)
    {
        ArgumentNullException.ThrowIfNull(backup);

        if (!backup.Enabled)
        {
            return;
        }

        if (backup.IntervalHours < 1)
        {
            failures.Add($"{nameof(ServerBackupOptions.IntervalHours)} must be at least 1.");
        }

        if (backup.Keep < 1)
        {
            failures.Add($"{nameof(ServerBackupOptions.Keep)} must be at least 1.");
        }

        if (backup.Folder is null || backup.CopyTo is null || backup.Password is null)
        {
            failures.Add($"{nameof(ServerOptions.Backup)} text options must not be null; leave them empty instead.");
        }
    }

    private static void ValidateTimeouts(List<string> failures, SessionTimeoutOptions timeouts)
    {
        ArgumentNullException.ThrowIfNull(timeouts);

        ValidateTimeout(failures, nameof(SessionTimeoutOptions.ConnectingMilliseconds), timeouts.ConnectingMilliseconds);
        ValidateTimeout(failures, nameof(SessionTimeoutOptions.AuthenticatingMilliseconds), timeouts.AuthenticatingMilliseconds);
        ValidateTimeout(failures, nameof(SessionTimeoutOptions.SelectingCharacterMilliseconds), timeouts.SelectingCharacterMilliseconds);
        ValidateTimeout(failures, nameof(SessionTimeoutOptions.LoadingContentMilliseconds), timeouts.LoadingContentMilliseconds);
        ValidateTimeout(failures, nameof(SessionTimeoutOptions.EnteringZoneMilliseconds), timeouts.EnteringZoneMilliseconds);
        ValidateTimeout(failures, nameof(SessionTimeoutOptions.ActiveIdleMilliseconds), timeouts.ActiveIdleMilliseconds);
        ValidateTimeout(failures, nameof(SessionTimeoutOptions.DrainingMilliseconds), timeouts.DrainingMilliseconds);
    }

    private static void ValidateTimeout(List<string> failures, string name, int value)
    {
        if (value < 0)
        {
            failures.Add($"{name} must not be negative.");
        }
    }

    private static void ValidatePasswordHashing(List<string> failures, PasswordHashingOptions hashing)
    {
        ArgumentNullException.ThrowIfNull(hashing);

        // Argon2 needs four blocks of 1 KiB per lane, or the first login fails.
        if (hashing.MemorySizeKb < Math.Max(8, 4L * hashing.Parallelism))
        {
            failures.Add(
                $"{nameof(PasswordHashingOptions.MemorySizeKb)} must be at least 8 and four per unit of parallelism.");
        }
        else if (hashing.MemorySizeKb > Argon2Parameters.MaxDecodedMemorySizeKb)
        {
            failures.Add(
                $"{nameof(PasswordHashingOptions.MemorySizeKb)} must not exceed {Argon2Parameters.MaxDecodedMemorySizeKb}.");
        }

        if (hashing.Iterations < 1)
        {
            failures.Add($"{nameof(PasswordHashingOptions.Iterations)} must be at least 1.");
        }
        else if (hashing.Iterations > Argon2Parameters.MaxDecodedIterations)
        {
            failures.Add(
                $"{nameof(PasswordHashingOptions.Iterations)} must not exceed {Argon2Parameters.MaxDecodedIterations}.");
        }

        if (hashing.Parallelism < 1)
        {
            failures.Add($"{nameof(PasswordHashingOptions.Parallelism)} must be at least 1.");
        }
        else if (hashing.Parallelism > Argon2Parameters.MaxDecodedParallelism)
        {
            failures.Add(
                $"{nameof(PasswordHashingOptions.Parallelism)} must not exceed {Argon2Parameters.MaxDecodedParallelism}.");
        }

        if (hashing.HashLength is < 16 or > 512)
        {
            failures.Add($"{nameof(PasswordHashingOptions.HashLength)} must be between 16 and 512.");
        }

        if (hashing.MaxConcurrentHashes < 1)
        {
            failures.Add($"{nameof(PasswordHashingOptions.MaxConcurrentHashes)} must be at least 1.");
        }
    }
}
