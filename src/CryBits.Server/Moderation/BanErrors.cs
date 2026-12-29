using CryBits.Core.Results;

namespace CryBits.Server.Moderation;

/// <summary>Stable ban service failures.</summary>
public static class BanErrors
{
    /// <summary>The ban target could not be resolved.</summary>
    public const string NotFound = "admin.target_not_found";

    /// <summary>The ban target is empty or malformed.</summary>
    public const string InvalidTarget = "admin.invalid_target";

    /// <summary>Durable storage failed.</summary>
    public const string PersistenceFailed = "admin.persistence_failed";

    /// <summary>Creates a not-found failure.</summary>
    /// <param name="message">The detail.</param>
    /// <returns>The error.</returns>
    public static Error NotFoundError(string message) => new(NotFound, message);

    /// <summary>Creates an invalid-target failure.</summary>
    /// <param name="message">The detail.</param>
    /// <returns>The error.</returns>
    public static Error InvalidTargetError(string message) => new(InvalidTarget, message);

    /// <summary>Creates a persistence failure.</summary>
    /// <param name="error">The persistence failure.</param>
    /// <returns>The error.</returns>
    public static Error PersistenceFailedError(Error error) =>
        new(PersistenceFailed, $"Durable storage failed: {error.Code}.");
}
