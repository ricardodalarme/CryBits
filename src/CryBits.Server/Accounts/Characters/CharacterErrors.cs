using CryBits.Core.Results;

namespace CryBits.Server.Accounts.Characters;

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

    /// <summary>The account's assigned staff role is not part of the pinned content revision.</summary>
    public const string MissingRole = "character.missing_role";

    /// <summary>The character is already live in a simulated zone.</summary>
    public const string AlreadyOnline = "character.already_online";

    /// <summary>No free spawn tile is available at the requested or adjacent tiles.</summary>
    public const string NoSpawnTile = "character.no_spawn_tile";

    /// <summary>The character's zone has no snapshot baseline yet.</summary>
    public const string NoBaseline = "character.no_baseline";

    /// <summary>Durable storage refused or failed the operation.</summary>
    public const string PersistenceFailed = "character.persistence_failed";

    /// <summary>Another character already has the name.</summary>
    public const string NameTaken = "character.name_taken";

    /// <summary>The account has no free character slot.</summary>
    public const string TooMany = "character.too_many";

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

    /// <summary>Creates a failure for a character whose assigned staff role the live content no longer defines.</summary>
    /// <param name="roleId">The content identity of the missing role.</param>
    /// <returns>The failure.</returns>
    public static Error MissingRoleError(Guid roleId) =>
        new(MissingRole, $"The character's staff role {roleId:D} is not part of the pinned content revision.");

    /// <summary>Creates a failure for a character that is already live in a zone.</summary>
    /// <param name="message">The human-readable detail.</param>
    public static Error AlreadyOnlineError(string message) => new(AlreadyOnline, message);

    /// <summary>Creates a failure for a spawn with no available tile.</summary>
    /// <param name="message">The human-readable detail.</param>
    public static Error NoSpawnTileError(string message) => new(NoSpawnTile, message);

    /// <summary>Creates a taken-name failure.</summary>
    public static Error NameTakenError() => new(NameTaken, "A character with that name already exists.");

    /// <summary>Creates a full-account failure.</summary>
    public static Error TooManyError() => new(TooMany, "The account has no free character slot.");

    /// <summary>Another session holds the character, or its last save is not stored yet.</summary>
    public const string InUse = "character.in_use";

    /// <summary>Creates an in-use failure.</summary>
    public static Error InUseError() => new(InUse, "The character is already playing.");
}
