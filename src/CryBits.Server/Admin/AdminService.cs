using CryBits.Persistence.Models;
using System.Text;
using CryBits.Core.Results;
using CryBits.Persistence;
using CryBits.Server.Auth;
using CryBits.Server.Persistence;
using CryBits.Server.Sessions;
using CryBits.Server.Ticking;
using CryBits.Server.World;
using Microsoft.Extensions.Logging;
using CryBits.Server.Observability;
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
    string RequestedBy = HostAdminAuthorization.HostRequester)
{
    /// <summary>The authenticated account that requested the command, or <see cref="Guid.Empty"/> for a host command.</summary>
    public Guid RequesterAccountId { get; init; }

    /// <summary>The account access level at authentication time; zero for an ordinary player.</summary>
    public byte AccessLevel { get; init; }

    /// <summary>A parser error when the command came from text, or <see langword="null"/>.</summary>
    public string? ArgumentError { get; init; }
}

/// <summary>
/// The result of an administrative command.
/// </summary>
/// <param name="Message">A human-readable summary.</param>
/// <param name="Values">Structured values for a CLI or an HTTP client.</param>
public sealed record AdminResult(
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
    /// <param name="required">What the command needs; <see cref="AdminPermission.None"/> for an unknown one.</param>
    /// <returns>Success, or an <see cref="AdminErrors.Unauthorized"/> failure.</returns>
    Result Authorize(AdminCommand command, AdminPermission required);
}

/// <summary>
/// The default administrative policy: only the local host console may run commands.
/// </summary>
public sealed class HostAdminAuthorization : IAdminAuthorization
{
    /// <summary>The requester name the local host console uses.</summary>
    public const string HostRequester = "host";

    /// <inheritdoc />
    public Result Authorize(AdminCommand command, AdminPermission required)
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
/// Admin commands read runtime state or enqueue a request; world and session mutations happen through the
/// session manager, the tick-boundary teleport queue, and the persistence boundary, never by a direct
/// world write from a network callback.
/// </remarks>
public interface IAdminService
{
    /// <summary>Executes one command.</summary>
    /// <param name="command">The command.</param>
    /// <param name="cancellationToken">Cancels the command.</param>
    /// <returns>The result, or a stable failure.</returns>
    Task<Result<AdminResult>> ExecuteAsync(
        AdminCommand command,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// The administrative commands: moderation, teleports, announcements, content reload and account recovery.
/// </summary>
/// <remarks>
/// Every attempt is authorized by <see cref="IAdminAuthorization"/> and recorded in the durable audit trail
/// before the result is returned. Mutating commands act through the session manager and tick-boundary
/// queues; a ban is stored durably before active sessions are safely drained.
/// </remarks>
public sealed class AdminService : IAdminService
{
    private const int MaxRecentAuditKeys = 32;
    private static readonly TimeSpan AuditCoalesceWindow = TimeSpan.FromMinutes(1);

    private readonly Lock _auditCoalesceGate = new();
    private readonly Dictionary<(string Requester, string Bucket, string ErrorCode), DateTimeOffset> _recentAudits = [];
    private readonly Dictionary<string, AdminCommandHandler> _commands;
    private readonly IAdminAuthorization _authorization;
    private readonly ILogger<AdminService> _logger;
    private readonly IPersistenceStoreFactory? _store;
    private readonly ServerTelemetry? _telemetry;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the service.</summary>
    /// <param name="sessions">The session manager.</param>
    /// <param name="world">The world runtime.</param>
    /// <param name="recovery">The account recovery service, or <see langword="null"/> when admin resets are unavailable.</param>
    /// <param name="authorization">The authorization policy, or <see langword="null"/> for the role-based policy.</param>
    /// <param name="logger">The audit logger, or <see langword="null"/> for a null logger.</param>
    /// <param name="store">The persistence scope factory, or <see langword="null"/> when audit persistence is disabled.</param>
    /// <param name="bans">The durable ban service, or <see langword="null"/> when bans are unavailable.</param>
    /// <param name="moderation">The in-memory mute state, or <see langword="null"/> when mutes are unavailable.</param>
    /// <param name="teleports">The tick-boundary teleport queue, or <see langword="null"/> when teleports are unavailable.</param>
    /// <param name="tickPersistence">The character persistence boundary, or <see langword="null"/> when save-all is unavailable.</param>
    /// <param name="content">The server's content, or <see langword="null"/> when there is none.</param>
    /// <param name="reloadSource">The content reload loader, or <see langword="null"/> when reload is unavailable.</param>
    /// <param name="telemetry">The optional OpenTelemetry-compatible telemetry, or <see langword="null"/> when off.</param>
    /// <param name="timeProvider">The clock, or <see langword="null"/> for the system clock.</param>
    /// <param name="tickControl">The development tick control, or <see langword="null"/> when unavailable.</param>
    /// <param name="development">Whether development-only commands are allowed.</param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    public AdminService(
        ISessionManager sessions,
        IWorldRuntime world,
        IAccountRecoveryService? recovery = null,
        IAdminAuthorization? authorization = null,
        ILogger<AdminService>? logger = null,
        IPersistenceStoreFactory? store = null,
        IBanService? bans = null,
        ModerationCache? moderation = null,
        AdminTeleportQueue? teleports = null,
        TickCharacterPersistence? tickPersistence = null,
        ContentHost? content = null,
        IContentReloadSource? reloadSource = null,
        ServerTelemetry? telemetry = null,
        TimeProvider? timeProvider = null,
        ITickControl? tickControl = null,
        bool development = false)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(world);
        _authorization = authorization ?? new RoleAdminAuthorization();
        _logger = logger ?? NullLogger<AdminService>.Instance;
        _store = store;
        _telemetry = telemetry;
        _timeProvider = timeProvider ?? TimeProvider.System;

        var players = new AdminPlayers(sessions, store);
        AdminCommandHandler[] commands =
        [
            new StatusCommand(sessions, world),
            new SessionsCommand(sessions),
            new ResetAccountCommand(recovery, players, _logger),
            new KickCommand(sessions, players),
            new BanCommand(sessions, players, bans),
            new UnbanCommand(players, bans),
            new MuteCommand(players, moderation, store, _timeProvider, muted: true),
            new MuteCommand(players, moderation, store, _timeProvider, muted: false),
            new TeleportCommand(sessions, players, teleports, content, world),
            new AnnounceCommand(sessions, content, _logger),
            new SaveAllCommand(sessions, tickPersistence),
            new ReloadContentCommand(content, reloadSource),
            new PauseCommand(tickControl, development),
            new ResumeCommand(tickControl, development),
            new StepCommand(tickControl, development),
        ];
        _commands = commands.ToDictionary(static command => command.Name, StringComparer.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    public async Task<Result<AdminResult>> ExecuteAsync(
        AdminCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var name = command.Name?.Trim() ?? string.Empty;
        var role = IsHost(command.RequestedBy)
            ? RoleAdminAuthorization.HostRole
            : AdminPermissions.RoleFor(command.AccessLevel);

        if (string.IsNullOrWhiteSpace(name))
        {
            var message = command.ArgumentError ?? "A command name is required.";
            _logger.LogWarning(
                "Admin command requested by {Requester} was refused with {ErrorCode}: {Message}",
                command.RequestedBy,
                AdminErrors.InvalidArguments,
                message);
            return await AuditFailureAwareAsync(
                    command,
                    role,
                    "invalid",
                    AdminErrors.InvalidArguments,
                    Result<AdminResult>.Fail(AdminErrors.InvalidArgumentsError(message)),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (command.ArgumentError is not null)
        {
            return await AuditFailureAwareAsync(
                    command,
                    role,
                    "invalid",
                    AdminErrors.InvalidArguments,
                    Result<AdminResult>.Fail(AdminErrors.InvalidArgumentsError(command.ArgumentError)),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        _ = _commands.TryGetValue(name, out var handler);
        var authorized = _authorization.Authorize(command, handler?.Permission ?? AdminPermission.None);
        if (authorized.IsFailure)
        {
            _logger.LogWarning(
                "Admin command {Command} for {Target} requested by {Requester} was refused with {ErrorCode}.",
                name,
                TargetOf(command),
                command.RequestedBy,
                authorized.Error.Code);
            return await AuditFailureAwareAsync(
                    command,
                    role,
                    "denied",
                    authorized.Error.Code,
                    Result<AdminResult>.Fail(authorized.Error),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        using var activity = _telemetry?.StartAdminActivity(name, command.RequestedBy);

        Result<AdminResult> result;
        try
        {
            result = handler is null
                ? Result<AdminResult>.Fail(AdminErrors.UnknownCommandError(command.Name!))
                : await handler.RunAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogError(
                exception,
                "Admin command {Command} requested by {Requester} threw.",
                name,
                command.RequestedBy);
            result = Result<AdminResult>.Fail(
                AdminErrors.PersistenceFailedError("The command failed unexpectedly."));
        }

        var outcome = result.IsSuccess ? "succeeded" : "failed";
        var errorCode = result.IsSuccess ? string.Empty : result.Error.Code;
        if (result.IsSuccess)
        {
            _logger.LogInformation(
                "Admin command {Command} for {Target} was requested by {Requester} and succeeded.",
                name,
                TargetOf(command),
                command.RequestedBy);
        }
        else
        {
            _logger.LogWarning(
                "Admin command {Command} for {Target} requested by {Requester} failed with {ErrorCode}.",
                name,
                TargetOf(command),
                command.RequestedBy,
                errorCode);
        }

        result = await AuditFailureAwareAsync(command, role, outcome, errorCode, result, cancellationToken)
            .ConfigureAwait(false);
        _telemetry?.RecordAdminCommand(name, outcome, errorCode, activity);
        return result;
    }

    private async Task<Result<AdminResult>> AuditFailureAwareAsync(
        AdminCommand command,
        AdminRole role,
        string outcome,
        string errorCode,
        Result<AdminResult> result,
        CancellationToken cancellationToken)
    {
        Result audited = await AuditAsync(command, role, outcome, errorCode, cancellationToken).ConfigureAwait(false);
        if (audited.IsFailure && result.IsSuccess)
        {
            return Result<AdminResult>.Fail(audited.Error);
        }

        return result;
    }

    private async Task<Result> AuditAsync(
        AdminCommand command,
        AdminRole role,
        string outcome,
        string errorCode,
        CancellationToken cancellationToken)
    {
        var record = new AdminAuditRecord(
            Guid.CreateVersion7(),
            _timeProvider.GetUtcNow(),
            Truncate(string.IsNullOrWhiteSpace(command.RequestedBy) ? "unknown" : command.RequestedBy, AdminAuditRecord.MaxTextLength),
            command.RequesterAccountId,
            (byte)role,
            Truncate(string.IsNullOrWhiteSpace(command.Name) ? "unknown" : command.Name.Trim(), AdminAuditRecord.MaxTextLength),
            TargetOf(command),
            outcome,
            Truncate(errorCode ?? string.Empty, AdminAuditRecord.MaxTextLength));

        if (_store is null)
        {
            return Result.Ok();
        }

        var coalesced = string.Equals(outcome, "denied", StringComparison.Ordinal)
            || string.Equals(errorCode, AdminErrors.UnknownCommand, StringComparison.Ordinal);
        if (coalesced && !TryReserveCoalescedAudit(record, outcome))
        {
            return Result.Ok();
        }

        try
        {
            await using var scope = await _store.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
            var written = await scope.AdminAudit.RecordAsync(record, cancellationToken).ConfigureAwait(false);
            if (written.IsFailure)
            {
                _logger.LogError(
                    "Recording the admin audit for {Command} requested by {Requester} failed with {ErrorCode}.",
                    record.Command,
                    record.Requester,
                    written.Error.Code);
                return Result.Fail(
                    AdminErrors.PersistenceFailedError(
                        $"The admin audit could not be recorded: {written.Error.Code}."));
            }

            return Result.Ok();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogError(
                exception,
                "Recording the admin audit for {Command} requested by {Requester} threw.",
                record.Command,
                record.Requester);
            return Result.Fail(
                AdminErrors.PersistenceFailedError("The admin audit could not be recorded."));
        }
    }

    private bool TryReserveCoalescedAudit(AdminAuditRecord record, string outcome)
    {
        var now = _timeProvider.GetUtcNow();
        var key = (
            record.Requester,
            string.Equals(record.ErrorCode, AdminErrors.UnknownCommand, StringComparison.Ordinal)
                ? "unknown"
                : record.Command,
            record.ErrorCode);

        lock (_auditCoalesceGate)
        {
            List<(string Requester, string Bucket, string ErrorCode)>? expired = null;
            foreach (var pair in _recentAudits)
            {
                if (now - pair.Value >= AuditCoalesceWindow)
                {
                    expired ??= [];
                    expired.Add(pair.Key);
                }
            }

            if (expired is not null)
            {
                foreach (var stale in expired)
                {
                    _recentAudits.Remove(stale);
                }
            }

            if (_recentAudits.ContainsKey(key))
            {
                _logger.LogDebug(
                    "Coalesced the {Outcome} admin audit for {Command} requested by {Requester}.",
                    outcome,
                    record.Command,
                    record.Requester);
                return false;
            }

            if (_recentAudits.Count >= MaxRecentAuditKeys)
            {
                _logger.LogWarning(
                    "Suppressed the {Outcome} admin audit for {Command} requested by {Requester}; the audit coalescing table is full.",
                    outcome,
                    record.Command,
                    record.Requester);
                return false;
            }

            _recentAudits[key] = now;
            return true;
        }
    }

    private static string TargetOf(AdminCommand command)
    {
        if (command.Arguments.Count == 0)
        {
            return string.Empty;
        }

        var joined = string.Join(
            ' ',
            command.Arguments
                .Where(static argument => !string.IsNullOrWhiteSpace(argument))
                .Select(static argument => argument.Trim()));
        return Truncate(joined, AdminAuditRecord.MaxTextLength);
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    private static bool IsHost(string? requestedBy) =>
        string.Equals(requestedBy, HostAdminAuthorization.HostRequester, StringComparison.Ordinal);
}
