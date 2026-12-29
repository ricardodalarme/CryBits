using CryBits.Core.Results;

namespace CryBits.Persistence.Records;

/// <summary>
/// The stable failure codes returned by persistence repository contracts.
/// </summary>
/// <remarks>
/// <para>
/// These codes are part of the persistence contract: server code and tests may switch on them, so no
/// code is ever renamed or reused. A message may be reworded freely.
/// </para>
/// <para>
/// Expected storage outcomes always travel through <see cref="Result{T}"/>; repositories never throw
/// for not-found, conflict, duplicate, invalid-state, or unavailable storage.
/// </para>
/// </remarks>
public static class PersistenceErrors
{
    /// <summary>The requested durable record does not exist.</summary>
    public const string NotFound = "persistence.not_found";

    /// <summary>The optimistic concurrency token no longer matches the stored record.</summary>
    public const string Conflict = "persistence.conflict";

    /// <summary>A unique key (normalized username, normalized character name, party member) already exists.</summary>
    public const string Duplicate = "persistence.duplicate";

    /// <summary>The storage is unreachable or the operation cannot be completed right now.</summary>
    public const string Unavailable = "persistence.unavailable";

    /// <summary>The stored or requested state violates a persistence invariant.</summary>
    public const string InvalidState = "persistence.invalid_state";

    /// <summary>Creates a not-found failure.</summary>
    /// <param name="message">The human-readable detail.</param>
    /// <returns>An <see cref="Error"/> carrying <see cref="NotFound"/>.</returns>
    public static Error NotFoundError(string message) => new(NotFound, message);

    /// <summary>Creates a concurrency-conflict failure.</summary>
    /// <param name="message">The human-readable detail.</param>
    /// <returns>An <see cref="Error"/> carrying <see cref="Conflict"/>.</returns>
    public static Error ConflictError(string message) => new(Conflict, message);

    /// <summary>Creates a duplicate-key failure.</summary>
    /// <param name="message">The human-readable detail.</param>
    /// <returns>An <see cref="Error"/> carrying <see cref="Duplicate"/>.</returns>
    public static Error DuplicateError(string message) => new(Duplicate, message);

    /// <summary>Creates an unavailable-storage failure.</summary>
    /// <param name="message">The human-readable detail.</param>
    /// <returns>An <see cref="Error"/> carrying <see cref="Unavailable"/>.</returns>
    public static Error UnavailableError(string message) => new(Unavailable, message);

    /// <summary>Creates an invalid-state failure.</summary>
    /// <param name="message">The human-readable detail.</param>
    /// <returns>An <see cref="Error"/> carrying <see cref="InvalidState"/>.</returns>
    public static Error InvalidStateError(string message) => new(InvalidState, message);
}
