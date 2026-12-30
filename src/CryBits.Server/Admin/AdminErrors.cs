using CryBits.Core.Results;

namespace CryBits.Server.Admin;

/// <summary>
/// Stable administrative failure codes.
/// </summary>
public static class AdminErrors
{
    /// <summary>The command name is not registered.</summary>
    public const string UnknownCommand = "admin.unknown_command";

    /// <summary>The command arguments are invalid.</summary>
    public const string InvalidArguments = "admin.invalid_arguments";

    /// <summary>The requester is not allowed to run the command.</summary>
    public const string Unauthorized = "admin.unauthorized";

    /// <summary>The target did not resolve to a known player, account, character or ban.</summary>
    public const string NotFound = "admin.not_found";

    /// <summary>A dependency required by the command is not configured.</summary>
    public const string Unavailable = "admin.unavailable";

    /// <summary>Durable storage failed.</summary>
    public const string PersistenceFailed = "admin.persistence_failed";

    /// <summary>A save-all flush did not finish before its deadline.</summary>
    public const string SaveFailed = "admin.save_failed";

    /// <summary>Reloading content failed; the previous content stays live.</summary>
    public const string ReloadFailed = "admin.reload_failed";

    /// <summary>Content cannot be reloaded because no reload source is configured.</summary>
    public const string ReloadUnavailable = "admin.reload_unavailable";

    /// <summary>The command is allowed only on a development server.</summary>
    public const string DevelopmentOnly = "admin.development_only";

    /// <summary>The requester is sending requests too quickly or has reached a limit.</summary>
    public const string RateLimited = "admin.rate_limited";

    /// <summary>The requester's staff role does not allow a duration as long as the one requested.</summary>
    public const string LimitExceeded = "admin.limit_exceeded";

    /// <summary>The command needs a second member of staff to run the same command within the approval window.</summary>
    public const string ApprovalPending = "admin.approval_pending";

    /// <summary>Creates an unknown-command failure.</summary>
    /// <param name="name">The attempted command.</param>
    public static Error UnknownCommandError(string name) =>
        new(UnknownCommand, $"The command '{name}' is not registered.");

    /// <summary>Creates an invalid-arguments failure.</summary>
    /// <param name="message">The detail.</param>
    public static Error InvalidArgumentsError(string message) => new(InvalidArguments, message);

    /// <summary>Creates an unauthorized failure.</summary>
    /// <param name="name">The attempted command.</param>
    public static Error UnauthorizedError(string name) =>
        new(Unauthorized, $"The requester is not allowed to run '{name}'.");

    /// <summary>Creates a not-found failure.</summary>
    /// <param name="message">The detail.</param>
    public static Error NotFoundError(string message) => new(NotFound, message);

    /// <summary>Creates an unavailable-dependency failure.</summary>
    /// <param name="message">The detail.</param>
    public static Error UnavailableError(string message) => new(Unavailable, message);

    /// <summary>Creates a development-only refusal.</summary>
    /// <param name="message">The detail.</param>
    /// <returns>The error.</returns>
    public static Error DevelopmentOnlyError(string message) => new(DevelopmentOnly, message);

    /// <summary>Creates a persistence failure.</summary>
    /// <param name="message">The detail.</param>
    public static Error PersistenceFailedError(string message) => new(PersistenceFailed, message);

    /// <summary>Creates a save-all failure.</summary>
    /// <param name="message">The detail.</param>
    public static Error SaveFailedError(string message) => new(SaveFailed, message);

    /// <summary>Creates a reload failure.</summary>
    /// <param name="message">The detail.</param>
    public static Error ReloadFailedError(string message) => new(ReloadFailed, message);

    /// <summary>Creates a reload-unavailable failure.</summary>
    /// <param name="message">The detail.</param>
    public static Error ReloadUnavailableError(string message) => new(ReloadUnavailable, message);

    /// <summary>Creates a role-limit failure.</summary>
    /// <param name="message">The detail.</param>
    /// <returns>The error.</returns>
    public static Error LimitExceededError(string message) => new(LimitExceeded, message);
}
