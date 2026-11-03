using CryBits.Server.Auth;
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

        if (string.IsNullOrWhiteSpace(options.ConnectionString) &&
            string.IsNullOrWhiteSpace(options.Persistence.ConnectionString))
        {
            failures.Add("A database connection string must be configured.");
        }

        if (!string.IsNullOrWhiteSpace(options.ContentServiceEndpoint) &&
            (!Uri.TryCreate(options.ContentServiceEndpoint, UriKind.Absolute, out var contentUri) ||
             (contentUri.Scheme != Uri.UriSchemeHttp && contentUri.Scheme != Uri.UriSchemeHttps)))
        {
            failures.Add($"{nameof(ServerOptions.ContentServiceEndpoint)} must be an absolute HTTP or HTTPS URI.");
        }

        ValidateQuic(failures, options.Quic);
        ValidatePersistence(failures, options.Persistence);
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
    /// An empty list is valid: the composed layout then serves its default zone. A non-empty list has to be a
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

    private static void ValidateQuic(List<string> failures, QuicServerOptions quic)
    {
        ArgumentNullException.ThrowIfNull(quic);

        if (string.IsNullOrWhiteSpace(quic.ListenHost))
        {
            failures.Add($"{nameof(QuicServerOptions.ListenHost)} must not be blank.");
        }

        if (quic.ListenPort is < 0 or > 65_535)
        {
            failures.Add($"{nameof(QuicServerOptions.ListenPort)} must be between 0 and 65535.");
        }

        if (string.IsNullOrWhiteSpace(quic.Alpn))
        {
            failures.Add($"{nameof(QuicServerOptions.Alpn)} must not be blank.");
        }

        if (quic.IdleTimeoutSeconds <= 0)
        {
            failures.Add($"{nameof(QuicServerOptions.IdleTimeoutSeconds)} must be greater than zero.");
        }

        if (quic.MaxBidirectionalStreams <= 0)
        {
            failures.Add($"{nameof(QuicServerOptions.MaxBidirectionalStreams)} must be greater than zero.");
        }

        if (quic.ShutdownDrainSeconds < 0)
        {
            failures.Add($"{nameof(QuicServerOptions.ShutdownDrainSeconds)} must not be negative.");
        }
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

        if (hashing.MemorySizeKb < 8)
        {
            failures.Add($"{nameof(PasswordHashingOptions.MemorySizeKb)} must be at least 8.");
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
