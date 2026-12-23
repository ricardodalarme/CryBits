using System.Text;
using CryBits.Core.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CryBits.Server.Admin;

/// <summary>
/// One administrative command.
/// </summary>
/// <param name="Name">The command name.</param>
/// <param name="Arguments">The positional arguments.</param>
/// <param name="RequestedBy">
/// Who requested the command, for authorization and audit. The host console uses
/// <see cref="HostAdminAuthorization.HostRequester"/>.
/// </param>
public sealed record AdminCommand(
    string Name,
    IReadOnlyList<string> Arguments,
    string RequestedBy = HostAdminAuthorization.HostRequester);

/// <summary>
/// The result of an administrative command.
/// </summary>
/// <param name="Message">A human-readable summary.</param>
/// <param name="Values">Structured values for a CLI or an HTTP client.</param>
public sealed record AdminCommandResult(
    string Message,
    IReadOnlyDictionary<string, string> Values)
{
    /// <summary>Writes the result shape, redacting values whose key names a secret.</summary>
    /// <param name="builder">The record text builder.</param>
    /// <returns>Always <see langword="true"/> so the base record prints its suffix.</returns>
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("Message = ");
        builder.Append(Message);
        builder.Append(", Values = { ");
        var first = true;
        foreach (var pair in Values)
        {
            if (!first)
            {
                builder.Append(", ");
            }

            first = false;
            builder.Append(pair.Key);
            builder.Append(" = ");
            builder.Append(IsSensitiveKey(pair.Key) ? "***" : pair.Value);
        }

        builder.Append(" }");
        return true;
    }

    private static bool IsSensitiveKey(string key) =>
        key.Contains("token", StringComparison.OrdinalIgnoreCase)
        || key.Contains("secret", StringComparison.OrdinalIgnoreCase)
        || key.Contains("password", StringComparison.OrdinalIgnoreCase);
}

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
}

/// <summary>
/// Decides whether a requester may run an administrative command.
/// </summary>
/// <remarks>
/// The engine ships a host-only policy; a host that exposes administration over another channel replaces
/// this seam with its own permission check.
/// </remarks>
public interface IAdminAuthorization
{
    /// <summary>Authorizes one command.</summary>
    /// <param name="command">The command and its requester.</param>
    /// <returns>Success, or an <see cref="AdminErrors.Unauthorized"/> failure.</returns>
    Result Authorize(AdminCommand command);
}

/// <summary>
/// The default administrative policy: only the local host console may run commands.
/// </summary>
public sealed class HostAdminAuthorization : IAdminAuthorization
{
    /// <summary>The requester name the local host console uses.</summary>
    public const string HostRequester = "host";

    /// <inheritdoc />
    public Result Authorize(AdminCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return string.Equals(command.RequestedBy, HostRequester, StringComparison.Ordinal)
            ? Result.Ok()
            : Result.Fail(AdminErrors.UnauthorizedError(command.Name));
    }
}

/// <summary>
/// The administrative command API.
/// </summary>
/// <remarks>
/// Admin commands read runtime state or enqueue a request; they never mutate the world directly. W7-I
/// extends the command set over this seam.
/// </remarks>
public interface IAdminService
{
    /// <summary>Executes one command.</summary>
    /// <param name="command">The command.</param>
    /// <param name="cancellationToken">Cancels the command.</param>
    /// <returns>The result, or a stable failure.</returns>
    Task<Result<AdminCommandResult>> ExecuteAsync(
        AdminCommand command,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// The read-only administrative commands available at the W7-A boundary.
/// </summary>
/// <remarks>
/// Commands inspect sessions and zones. A mutating command lands in W7-I through the command API, never
/// through a direct world write.
/// </remarks>
public sealed class AdminService : IAdminService
{
    private readonly Sessions.ISessionManager _sessions;
    private readonly World.IWorldRuntime _world;
    private readonly Auth.IAccountRecoveryService? _recovery;
    private readonly IAdminAuthorization _authorization;
    private readonly ILogger<AdminService> _logger;

    /// <summary>Creates the service.</summary>
    /// <param name="sessions">The session manager.</param>
    /// <param name="world">The world runtime.</param>
    /// <param name="recovery">The account recovery service, or <see langword="null"/> when admin resets are unavailable.</param>
    /// <param name="authorization">The authorization policy, or <see langword="null"/> for the host-only policy.</param>
    /// <param name="logger">The audit logger, or <see langword="null"/> for a null logger.</param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    public AdminService(
        Sessions.ISessionManager sessions,
        World.IWorldRuntime world,
        Auth.IAccountRecoveryService? recovery = null,
        IAdminAuthorization? authorization = null,
        ILogger<AdminService>? logger = null)
    {
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _recovery = recovery;
        _authorization = authorization ?? new HostAdminAuthorization();
        _logger = logger ?? NullLogger<AdminService>.Instance;
    }

    /// <inheritdoc />
    public Task<Result<AdminCommandResult>> ExecuteAsync(
        AdminCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.Name))
        {
            return Task.FromResult(
                Result<AdminCommandResult>.Fail(
                    AdminErrors.InvalidArgumentsError("A command name is required.")));
        }

        var authorized = _authorization.Authorize(command);
        if (authorized.IsFailure)
        {
            _logger.LogWarning(
                "Admin command {Command} requested by {Requester} was refused with {ErrorCode}.",
                command.Name,
                command.RequestedBy,
                authorized.Error.Code);
            return Task.FromResult(Result<AdminCommandResult>.Fail(authorized.Error));
        }

        switch (command.Name.ToLowerInvariant())
        {
            case "status":
                return Task.FromResult(Result<AdminCommandResult>.Ok(Status()));
            case "sessions":
                return Task.FromResult(Result<AdminCommandResult>.Ok(Sessions()));
            case "reset-account":
                return ResetAccountAsync(command, cancellationToken);
            default:
                return Task.FromResult(
                    Result<AdminCommandResult>.Fail(AdminErrors.UnknownCommandError(command.Name)));
        }
    }

    private async Task<Result<AdminCommandResult>> ResetAccountAsync(
        AdminCommand command,
        CancellationToken cancellationToken)
    {
        if (_recovery is null)
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.InvalidArgumentsError("Account recovery is not configured."));
        }

        if (command.Arguments.Count != 1 || string.IsNullOrWhiteSpace(command.Arguments[0]))
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.InvalidArgumentsError("Usage: reset-account <username>."));
        }

        var username = command.Arguments[0].Trim();
        var issued = await _recovery
            .IssueAdminResetTokenAsync(username, cancellationToken)
            .ConfigureAwait(false);
        if (issued.IsFailure)
        {
            _logger.LogWarning(
                "Admin command reset-account for {Username} requested by {Requester} failed with {ErrorCode}.",
                username,
                command.RequestedBy,
                issued.Error.Code);
            return Result<AdminCommandResult>.Fail(issued.Error);
        }

        _logger.LogInformation(
            "Admin command reset-account for {Username} was requested by {Requester} and issued a reset token.",
            username,
            command.RequestedBy);

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["resetToken"] = issued.Value.ResetToken,
            ["expiresAt"] = issued.Value.ExpiresAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
        };
        return Result<AdminCommandResult>.Ok(
            new AdminCommandResult(
                $"Issued a single-use reset token for '{username}'. The player uses it to set a new password.",
                values));
    }

    private AdminCommandResult Status()
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["sessions"] = _sessions.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["contentReady"] = _world.IsContentReady.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["contentRevision"] = _world.ContentRevision.Value.ToString("D"),
        };

        return new AdminCommandResult("Server status.", values);
    }

    private AdminCommandResult Sessions() =>
        new(
            $"{_sessions.Count} active session(s).",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["count"] = _sessions.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            });
}
