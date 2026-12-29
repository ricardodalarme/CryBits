using CryBits.Core.Results;

namespace CryBits.Persistence.EntityFrameworkCore.Archive;

/// <summary>
/// Stable failure codes of the backup and restore operations.
/// </summary>
/// <remarks>
/// Like the repository errors these codes are part of the operator contract: the CLI and the server
/// health path switch on them, so a code is never renamed or reused.
/// </remarks>
public static class BackupErrors
{
    /// <summary>The backup file or folder does not exist.</summary>
    public const string NotFound = "backup.not_found";

    /// <summary>The backup file is not a CryBits backup, is cut short, or has an unsupported version.</summary>
    public const string InvalidFormat = "backup.invalid_format";

    /// <summary>A protected backup could not be decrypted with the supplied password.</summary>
    public const string WrongPassword = "backup.wrong_password";

    /// <summary>A file inside the backup does not match the checksum recorded in its manifest.</summary>
    public const string Corrupt = "backup.corrupt";

    /// <summary>The backup request or restore target is invalid.</summary>
    public const string InvalidRequest = "backup.invalid_request";

    /// <summary>The database could not be read or dumped.</summary>
    public const string DatabaseFailed = "backup.database_failed";

    /// <summary>The backup could not be created or written.</summary>
    public const string CreateFailed = "backup.create_failed";

    /// <summary>The restore could not be applied.</summary>
    public const string RestoreFailed = "backup.restore_failed";

    /// <summary>An in-place restore would replace existing data and was not confirmed.</summary>
    public const string ConfirmationRequired = "backup.confirmation_required";

    /// <summary>The target folder already holds files and was not cleared.</summary>
    public const string TargetExists = "backup.target_exists";

    /// <summary>The named character is not present in the backup or the target database.</summary>
    public const string CharacterNotFound = "backup.character_not_found";

    /// <summary>The single-character operation is not supported for this backup provider.</summary>
    public const string Unsupported = "backup.unsupported";

    /// <summary>Creates a not-found failure.</summary>
    /// <param name="message">The human-readable detail.</param>
    /// <returns>An <see cref="Error"/> carrying <see cref="NotFound"/>.</returns>
    public static Error NotFoundError(string message) => new(NotFound, message);

    /// <summary>Creates an invalid-format failure.</summary>
    /// <param name="message">The human-readable detail.</param>
    /// <returns>An <see cref="Error"/> carrying <see cref="InvalidFormat"/>.</returns>
    public static Error InvalidFormatError(string message) => new(InvalidFormat, message);

    /// <summary>Creates a wrong-password failure.</summary>
    /// <param name="message">The human-readable detail.</param>
    /// <returns>An <see cref="Error"/> carrying <see cref="WrongPassword"/>.</returns>
    public static Error WrongPasswordError(string message) => new(WrongPassword, message);

    /// <summary>Creates a corrupt-backup failure.</summary>
    /// <param name="message">The human-readable detail.</param>
    /// <returns>An <see cref="Error"/> carrying <see cref="Corrupt"/>.</returns>
    public static Error CorruptError(string message) => new(Corrupt, message);

    /// <summary>Creates an invalid-request failure.</summary>
    /// <param name="message">The human-readable detail.</param>
    /// <returns>An <see cref="Error"/> carrying <see cref="InvalidRequest"/>.</returns>
    public static Error InvalidRequestError(string message) => new(InvalidRequest, message);

    /// <summary>Creates a database failure.</summary>
    /// <param name="message">The human-readable detail.</param>
    /// <returns>An <see cref="Error"/> carrying <see cref="DatabaseFailed"/>.</returns>
    public static Error DatabaseFailedError(string message) => new(DatabaseFailed, message);

    /// <summary>Creates a backup-creation failure.</summary>
    /// <param name="message">The human-readable detail.</param>
    /// <returns>An <see cref="Error"/> carrying <see cref="CreateFailed"/>.</returns>
    public static Error CreateFailedError(string message) => new(CreateFailed, message);

    /// <summary>Creates a restore failure.</summary>
    /// <param name="message">The human-readable detail.</param>
    /// <returns>An <see cref="Error"/> carrying <see cref="RestoreFailed"/>.</returns>
    public static Error RestoreFailedError(string message) => new(RestoreFailed, message);

    /// <summary>Creates a confirmation-required failure.</summary>
    /// <param name="message">The human-readable detail.</param>
    /// <returns>An <see cref="Error"/> carrying <see cref="ConfirmationRequired"/>.</returns>
    public static Error ConfirmationRequiredError(string message) => new(ConfirmationRequired, message);

    /// <summary>Creates a target-exists failure.</summary>
    /// <param name="message">The human-readable detail.</param>
    /// <returns>An <see cref="Error"/> carrying <see cref="TargetExists"/>.</returns>
    public static Error TargetExistsError(string message) => new(TargetExists, message);

    /// <summary>Creates a character-not-found failure.</summary>
    /// <param name="message">The human-readable detail.</param>
    /// <returns>An <see cref="Error"/> carrying <see cref="CharacterNotFound"/>.</returns>
    public static Error CharacterNotFoundError(string message) => new(CharacterNotFound, message);

    /// <summary>Creates an unsupported-operation failure.</summary>
    /// <param name="message">The human-readable detail.</param>
    /// <returns>An <see cref="Error"/> carrying <see cref="Unsupported"/>.</returns>
    public static Error UnsupportedError(string message) => new(Unsupported, message);
}
