using CryBits.Core.Results;

namespace CryBits.Server.Characters;

/// <summary>
/// Stable character-lifecycle failure codes.
/// </summary>
/// <remarks>
/// Codes are part of the server contract: callers branch on them, and messages may be reworded freely.
/// A missing required component is always an explicit failure, never a silent default.
/// </remarks>
public static class CharacterErrors
{
    /// <summary>The character does not exist.</summary>
    public const string NotFound = "character.not_found";

    /// <summary>The character does not belong to the authenticated account.</summary>
    public const string NotOwned = "character.not_owned";

    /// <summary>The durable character state is missing a required field or component.</summary>
    public const string MissingState = "character.missing_state";

    /// <summary>The requested name is invalid or already taken.</summary>
    public const string InvalidName = "character.invalid_name";

    /// <summary>The character cannot enter because content is not ready.</summary>
    public const string ContentNotReady = "character.content_not_ready";

    /// <summary>The character's zone has no snapshot baseline yet.</summary>
    public const string NoBaseline = "character.no_baseline";

    /// <summary>Durable storage refused or failed the operation.</summary>
    public const string PersistenceFailed = "character.persistence_failed";

    /// <summary>Creates a not-found failure.</summary>
    public static Error NotFoundError(string message) => new(NotFound, message);

    /// <summary>Creates a not-owned failure.</summary>
    public static Error NotOwnedError(string message) => new(NotOwned, message);

    /// <summary>Creates a missing-state failure.</summary>
    /// <param name="field">The missing field or component.</param>
    public static Error MissingStateError(string field) =>
        new(MissingState, $"The durable character state is missing required data: {field}.");

    /// <summary>Creates an invalid-name failure.</summary>
    public static Error InvalidNameError(string message) => new(InvalidName, message);

    /// <summary>Creates a persistence-failure result.</summary>
    /// <param name="error">The persistence failure.</param>
    public static Error PersistenceFailedError(Error error) =>
        new(PersistenceFailed, $"Durable storage failed: {error.Code}.");

    /// <summary>Creates a failure for a character that cannot enter because live content does not describe it.</summary>
    /// <param name="message">The human-readable detail.</param>
    public static Error ContentNotReadyError(string message) => new(ContentNotReady, message);
}
