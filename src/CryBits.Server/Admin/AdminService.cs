using System.Collections.Immutable;
using System.Text;
using CryBits.Core.Ids;
using CryBits.Core.Results;
using CryBits.Networking.Messages;
using CryBits.Server.Accounts.Login;
using CryBits.Server.Admin.Commands;
using CryBits.Server.Admin.Reports;
using CryBits.Server.Admin.Roles;
using CryBits.Server.Metrics;
using CryBits.Server.Moderation;
using CryBits.Server.Saving;
using CryBits.Server.Sessions;
using CryBits.Server.Ticking;
using CryBits.Server.Zones;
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
    string RequestedBy = HostAdminAuthorization.HostRequester
)
{
    /// <summary>The authenticated account that requested the command, or <see cref="Guid.Empty"/> for a host command.</summary>
    public Guid RequesterAccountId { get; init; }

    /// <summary>The account access level at authentication time; zero for an ordinary player.</summary>
    public byte AccessLevel { get; init; }

    /// <summary>
    /// The rights the service resolved from the account's staff role, or <see langword="null"/> to derive them
    /// from <see cref="AccessLevel"/>.
    /// </summary>
    public AdminPermission? ResolvedRights { get; init; }

    /// <summary>The content identity of the requester's assigned staff role, or empty for a built-in level.</summary>
    public Guid StaffRoleId { get; init; }

    /// <summary>Whether the requester's assigned staff role no longer exists in the live content.</summary>
    public bool StaffRoleMissing { get; init; }

    /// <summary>Whether the requester holds every permission and outranks every other role.</summary>
    public bool IsOwner { get; init; }

    /// <summary>The longest ban the requester's role may issue, or <see langword="null"/> for unlimited.</summary>
    public int? MaxBanHours { get; init; }

    /// <summary>The longest mute the requester's role may issue, or <see langword="null"/> for unlimited.</summary>
    public int? MaxMuteHours { get; init; }

    /// <summary>The maps the requester's role may act on, or empty for every map.</summary>
    public ImmutableArray<MapId> AllowedMaps { get; init; } = [];

    /// <summary>Whether the requester's role needs a second member of staff for the strongest actions.</summary>
    public bool NeedsSecondStaff { get; init; }

    /// <summary>Whether the requester's role requires an extra login confirmation.</summary>
    public bool RequiresExtraLogin { get; init; }

    /// <summary>Whether the requester's role cannot trade or drop to players.</summary>
    public bool CannotTradeOrDrop { get; init; }

    /// <summary>Whether the requester's role stays out of rankings.</summary>
    public bool HiddenFromRankings { get; init; }

    /// <summary>A parser error when the command came from text, or <see langword="null"/>.</summary>
    public string? ArgumentError { get; init; }
}

/// <summary>
/// The result of an administrative command.
/// </summary>
/// <param name="Message">A human-readable summary.</param>
/// <param name="Values">Structured values for a CLI or an HTTP client.</param>
public sealed record AdminResult(string Message, IReadOnlyDictionary<string, string> Values)
{
#pragma warning disable IDE0051 // The compiler calls PrintMembers from ToString; it redacts values with secret-like keys.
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
#pragma warning restore IDE0051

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

    /// <summary>Whether a requester is the local host console.</summary>
    /// <param name="requestedBy">The requester name.</param>
    /// <returns><see langword="true"/> when it is the host console.</returns>
    public static bool IsHost(string? requestedBy) =>
        string.Equals(requestedBy, HostRequester, StringComparison.Ordinal);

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
public interface IAdminService : IStaffCommands
{
    /// <summary>Executes one command.</summary>
    /// <param name="command">The command.</param>
    /// <param name="cancellationToken">Cancels the command.</param>
    /// <returns>The result, or a stable failure.</returns>
    Task<Result<AdminResult>> ExecuteAsync(AdminCommand command, CancellationToken cancellationToken = default);

    Task<StaffReply> IStaffCommands.ExecuteAsync(
        AdminCommandRequest request,
        string requestedBy,
        Guid accountId,
        byte accessLevel,
        CancellationToken cancellationToken
    ) => StaffCommandWire.ExecuteAsync(this, request, requestedBy, accountId, accessLevel, cancellationToken);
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
    private readonly AdminApprovals _approvals;
    private readonly AdminAuditLog _audit;
    private readonly Dictionary<string, AdminCommandHandler> _commands;
    private readonly IAdminAuthorization _authorization;
    private readonly StaffRoleResolver _roles;
    private readonly ReportBoard _reports;
    private readonly ILogger<AdminService> _logger;
    private readonly ServerTelemetry? _telemetry;
    private readonly StaffProfileRefreshQueue? _staffProfiles;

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
    /// <param name="staffProfiles">The tick-boundary queue that refreshes online profiles after a role change, or <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    // Every admin command dependency meets here so the command table, approvals and audit share one composition.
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
        bool development = false,
        StaffProfileRefreshQueue? staffProfiles = null
    )
    {
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(world);
        _authorization = authorization ?? new RoleAdminAuthorization(content);
        _logger = logger ?? NullLogger<AdminService>.Instance;
        _telemetry = telemetry;
        _staffProfiles = staffProfiles;
        _roles = new StaffRoleResolver(store, content);
        _reports = new ReportBoard();
        var resolvedTime = timeProvider ?? TimeProvider.System;
        _approvals = new AdminApprovals(resolvedTime, content);
        _audit = new AdminAuditLog(_logger, store, content, resolvedTime);

        var players = new AdminPlayers(sessions, store, content);
        AdminCommandHandler[] commands =
        [
            new StatusCommand(sessions, world),
            new SessionsCommand(sessions),
            new ResetAccountCommand(recovery, players, _logger),
            new KickCommand(sessions, players),
            new BanCommand(sessions, players, bans, resolvedTime, content),
            new UnbanCommand(players, bans),
            new MuteCommand(players, moderation, store, resolvedTime, muted: true, content),
            new MuteCommand(players, moderation, store, resolvedTime, muted: false, content),
            new TeleportCommand(sessions, players, teleports, content, world),
            new AnnounceCommand(sessions, content, _logger),
            new SaveAllCommand(sessions, tickPersistence),
            new ReloadContentCommand(content, reloadSource),
            new PauseCommand(tickControl, development),
            new ResumeCommand(tickControl, development),
            new StepCommand(tickControl, development),
            new ReportCommand(_reports, resolvedTime, content),
            new ReportsCommand(_reports, resolvedTime, content),
            new AssignRoleCommand(players, store, content, resolvedTime),
            new RevokeRoleCommand(players, store),
        ];
        _commands = commands.ToDictionary(static command => command.Name, StringComparer.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    public async Task<Result<AdminResult>> ExecuteAsync(
        AdminCommand command,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(command);

        var name = command.Name?.Trim() ?? string.Empty;
        var role = HostAdminAuthorization.IsHost(command.RequestedBy)
            ? RoleAdminAuthorization.HostRole
            : AdminPermissions.RoleFor(command.AccessLevel);

        if (string.IsNullOrWhiteSpace(name))
        {
            var message = command.ArgumentError ?? "A command name is required.";
            _logger.LogWarning(
                "Admin command requested by {Requester} was refused with {ErrorCode}: {Message}",
                command.RequestedBy,
                AdminErrors.InvalidArguments,
                message
            );
            return await _audit
                .AuditFailureAwareAsync(
                    command,
                    role,
                    "invalid",
                    AdminErrors.InvalidArguments,
                    Result<AdminResult>.Fail(AdminErrors.InvalidArgumentsError(message)),
                    cancellationToken
                )
                .ConfigureAwait(false);
        }

        if (command.ArgumentError is not null)
        {
            return await _audit
                .AuditFailureAwareAsync(
                    command,
                    role,
                    "invalid",
                    AdminErrors.InvalidArguments,
                    Result<AdminResult>.Fail(AdminErrors.InvalidArgumentsError(command.ArgumentError)),
                    cancellationToken
                )
                .ConfigureAwait(false);
        }

        _ = _commands.TryGetValue(name, out var handler);
        var required = handler?.Permission ?? AdminPermission.None;
        StaffResolution resolution;
        if (HostAdminAuthorization.IsHost(command.RequestedBy))
        {
            resolution = StaffRoleResolver.Host;
        }
        else if (required == AdminPermission.None)
        {
            // Permission-free commands, such as a player report, need no role lookup: a hostile client
            // must not turn allowed or rate-limited requests into persistence reads.
            resolution = StaffRoleResolver.BuiltIn(command.AccessLevel);
        }
        else
        {
            var resolved = await _roles
                .ResolveAsync(command.RequesterAccountId, command.AccessLevel, cancellationToken)
                .ConfigureAwait(false);
            if (resolved.IsFailure)
            {
                return await _audit
                    .AuditFailureAwareAsync(
                        command,
                        role,
                        "denied",
                        resolved.Error.Code,
                        Result<AdminResult>.Fail(resolved.Error),
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            }

            resolution = resolved.Value;
        }

        command = command with
        {
            ResolvedRights = resolution.Rights,
            StaffRoleId = resolution.RoleId,
            StaffRoleMissing = resolution.MissingRole,
            IsOwner = resolution.IsOwner,
            MaxBanHours = resolution.MaxBanHours,
            MaxMuteHours = resolution.MaxMuteHours,
            AllowedMaps = resolution.AllowedMaps.IsDefault ? [] : resolution.AllowedMaps,
            NeedsSecondStaff = resolution.NeedsSecondStaff,
            RequiresExtraLogin = resolution.RequiresExtraLogin,
            CannotTradeOrDrop = resolution.CannotTradeOrDrop,
            HiddenFromRankings = resolution.HiddenFromRankings,
        };
        if (resolution.RoleId != Guid.Empty)
        {
            // A content-defined role carries no built-in level; the audit records the base level.
            role = AdminRole.Player;
        }

        var authorized = _authorization.Authorize(command, required);
        if (authorized.IsFailure)
        {
            _logger.LogWarning(
                "Admin command {Command} for {Target} requested by {Requester} was refused with {ErrorCode}.",
                name,
                AdminAuditLog.TargetOf(command),
                command.RequestedBy,
                authorized.Error.Code
            );
            return await _audit
                .AuditFailureAwareAsync(
                    command,
                    role,
                    "denied",
                    authorized.Error.Code,
                    Result<AdminResult>.Fail(authorized.Error),
                    cancellationToken
                )
                .ConfigureAwait(false);
        }

        if (
            handler is not null
            && !HostAdminAuthorization.IsHost(command.RequestedBy)
            && resolution.NeedsSecondStaff
            && handler.IsStrongAction
        )
        {
            var hold = _approvals.HoldForSecondStaff(command, name);
            if (hold is not null)
            {
                _logger.LogInformation(
                    "Admin command {Command} for {Target} requested by {Requester} is waiting for a second member of staff.",
                    name,
                    AdminAuditLog.TargetOf(command),
                    command.RequestedBy
                );
                return await _audit
                    .AuditFailureAwareAsync(
                        command,
                        role,
                        "pending",
                        AdminErrors.ApprovalPending,
                        Result<AdminResult>.Fail(new Error(AdminErrors.ApprovalPending, hold.Message)),
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            }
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
                command.RequestedBy
            );
            result = Result<AdminResult>.Fail(AdminErrors.PersistenceFailedError("The command failed unexpectedly."));
        }

        var outcome = result.IsSuccess ? "succeeded" : "failed";
        var errorCode = result.IsSuccess ? string.Empty : result.Error.Code;
        if (result.IsSuccess)
        {
            _logger.LogInformation(
                "Admin command {Command} for {Target} was requested by {Requester} and succeeded.",
                name,
                AdminAuditLog.TargetOf(command),
                command.RequestedBy
            );
        }
        else
        {
            _logger.LogWarning(
                "Admin command {Command} for {Target} requested by {Requester} failed with {ErrorCode}.",
                name,
                AdminAuditLog.TargetOf(command),
                command.RequestedBy,
                errorCode
            );
        }

        if (result.IsSuccess)
        {
            QueueStaffProfileRefresh(name, result.Value);
        }

        result = await _audit
            .AuditFailureAwareAsync(command, role, outcome, errorCode, result, cancellationToken)
            .ConfigureAwait(false);
        _telemetry?.RecordAdminCommand(name, outcome, errorCode, activity);
        return result;
    }

    private void QueueStaffProfileRefresh(string name, AdminResult result)
    {
        if (_staffProfiles is null)
        {
            return;
        }

        if (
            string.Equals(name, "assign-role", StringComparison.OrdinalIgnoreCase)
            && result.Values.TryGetValue("account", out var accountText)
            && result.Values.TryGetValue("role", out var roleText)
            && Guid.TryParse(accountText, out var accountId)
            && Guid.TryParse(roleText, out var roleId)
            && accountId != Guid.Empty
            && roleId != Guid.Empty
        )
        {
            if (!_staffProfiles.TryEnqueue(new StaffProfileRefreshRequest(accountId, roleId)))
            {
                _logger.LogWarning(
                    "The online staff profile refresh for account {AccountId} could not be queued; the role change is stored and applies on the next login.",
                    accountId
                );
            }

            return;
        }

        if (
            string.Equals(name, "revoke-role", StringComparison.OrdinalIgnoreCase)
            && result.Values.TryGetValue("account", out var revokedText)
            && Guid.TryParse(revokedText, out var revokedAccountId)
            && revokedAccountId != Guid.Empty
        )
        {
            if (!_staffProfiles.TryEnqueue(new StaffProfileRefreshRequest(revokedAccountId, Guid.Empty)))
            {
                _logger.LogWarning(
                    "The online staff profile refresh for account {AccountId} could not be queued; the revoke applies on the next login.",
                    revokedAccountId
                );
            }
        }
    }
}
