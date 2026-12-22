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

        if (options.Persistence.Provider != ServerPersistenceProvider.Sqlite &&
            string.IsNullOrWhiteSpace(options.ConnectionString) &&
            string.IsNullOrWhiteSpace(options.Persistence.ConnectionString))
        {
            failures.Add("A database connection string must be configured.");
        }

        ValidateNetwork(failures, options.Network);
        ValidatePersistence(failures, options.Persistence);
        ValidateTimeouts(failures, options.SessionTimeouts);
        ValidatePasswordHashing(failures, options.PasswordHashing);
        ValidateZones(failures, options.ZoneIds);
        ValidateRegistration(failures, options);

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

    private static void ValidateRegistration(List<string> failures, ServerOptions options)
    {
        if (!Enum.IsDefined(options.RegistrationMode))
        {
            failures.Add($"{nameof(ServerOptions.RegistrationMode)} is not a recognized registration mode.");
            return;
        }

        // The legacy flag means closed unless it is true; it conflicts only when it asks for closed while
        // the explicit mode asks for invite-only. OpenRegistration=false with the default Open mode and
        // with an explicit Closed mode both agree that sign-up is closed.
        if (!options.OpenRegistration && options.RegistrationMode == RegistrationMode.InviteOnly)
        {
            failures.Add(
                $"{nameof(ServerOptions.OpenRegistration)} conflicts with {nameof(ServerOptions.RegistrationMode)}; configure one sign-up mode.");
        }

        var inviteCodes = options.ResolveInviteCodes();
        if (options.ResolveRegistrationMode() == RegistrationMode.InviteOnly && inviteCodes.Length == 0)
        {
            failures.Add(
                $"{nameof(ServerOptions.InviteCode)} or {nameof(ServerOptions.InviteCodes)} must contain at least one code when {nameof(ServerOptions.RegistrationMode)} is InviteOnly.");
        }

        foreach (var code in options.InviteCodes ?? [])
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                failures.Add($"{nameof(ServerOptions.InviteCodes)} must not contain blank entries.");
                break;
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
