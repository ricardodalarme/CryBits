using CryBits.Core.Results;

namespace CryBits.Server.Admin;

/// <summary>
/// One administrative command.
/// </summary>
/// <param name="Name">The command name.</param>
/// <param name="Arguments">The positional arguments.</param>
public sealed record AdminCommand(string Name, IReadOnlyList<string> Arguments);

/// <summary>
/// The result of an administrative command.
/// </summary>
/// <param name="Message">A human-readable summary.</param>
/// <param name="Values">Structured values for a CLI or an HTTP client.</param>
public sealed record AdminCommandResult(
    string Message,
    IReadOnlyDictionary<string, string> Values);

/// <summary>
/// Stable administrative failure codes.
/// </summary>
public static class AdminErrors
{
    /// <summary>The command name is not registered.</summary>
    public const string UnknownCommand = "admin.unknown_command";

    /// <summary>The command arguments are invalid.</summary>
    public const string InvalidArguments = "admin.invalid_arguments";

    /// <summary>Creates an unknown-command failure.</summary>
    /// <param name="name">The attempted command.</param>
    public static Error UnknownCommandError(string name) =>
        new(UnknownCommand, $"The command '{name}' is not registered.");

    /// <summary>Creates an invalid-arguments failure.</summary>
    /// <param name="message">The detail.</param>
    public static Error InvalidArgumentsError(string message) => new(InvalidArguments, message);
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

    /// <summary>Creates the service.</summary>
    /// <param name="sessions">The session manager.</param>
    /// <param name="world">The world runtime.</param>
    /// <param name="recovery">The account recovery service, or <see langword="null"/> when admin resets are unavailable.</param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    public AdminService(
        Sessions.ISessionManager sessions,
        World.IWorldRuntime world,
        Auth.IAccountRecoveryService? recovery = null)
    {
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _recovery = recovery;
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

        var issued = await _recovery
            .IssueAdminResetTokenAsync(command.Arguments[0], cancellationToken)
            .ConfigureAwait(false);
        if (issued.IsFailure)
        {
            return Result<AdminCommandResult>.Fail(issued.Error);
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["resetToken"] = issued.Value.ResetToken,
            ["expiresAt"] = issued.Value.ExpiresAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
        };
        return Result<AdminCommandResult>.Ok(
            new AdminCommandResult(
                $"Issued a single-use reset token for '{command.Arguments[0].Trim()}'. The player uses it to set a new password.",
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
