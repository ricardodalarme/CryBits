using System.Globalization;
using System.Net;
using System.Text;
using CryBits.Content.Catalogs;
using CryBits.Content.Localization;
using CryBits.Contracts.Movement.Collision;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Collections;
using CryBits.Core.Results;
using CryBits.Networking.Messages;
using CryBits.Persistence;
using CryBits.Persistence.Models;
using CryBits.Server.Auth;
using CryBits.Server.Characters;
using CryBits.Server.Observability;
using CryBits.Server.Persistence;
using CryBits.Server.Sessions;
using CryBits.Server.Ticking;
using CryBits.Server.World;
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
    Task<Result<AdminCommandResult>> ExecuteAsync(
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
    private static readonly TimeSpan SaveAllTimeout = TimeSpan.FromSeconds(5);
    private const int MaxRecentAuditKeys = 32;
    private static readonly TimeSpan AuditCoalesceWindow = TimeSpan.FromMinutes(1);

    private readonly ISessionManager _sessions;
    private readonly Lock _auditCoalesceGate = new();
    private readonly Dictionary<(string Requester, string Bucket, string ErrorCode), DateTimeOffset> _recentAudits = [];
    private readonly IWorldRuntime _world;
    private readonly IAccountRecoveryService? _recovery;
    private readonly IAdminAuthorization _authorization;
    private readonly ILogger<AdminService> _logger;
    private readonly IPersistenceStoreFactory? _store;
    private readonly IBanService? _bans;
    private readonly ModerationCache? _moderation;
    private readonly AdminTeleportQueue? _teleports;
    private readonly TickCharacterPersistence? _tickPersistence;
    private readonly IContentReadiness? _content;
    private readonly ContentReadinessState? _contentState;
    private readonly IContentReloadSource? _reloadSource;
    private readonly ServerTelemetry? _telemetry;
    private readonly TimeProvider _timeProvider;
    private readonly ITickControl? _tickControl;
    private readonly bool _development;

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
    /// <param name="content">The live content readiness source, or <see langword="null"/>.</param>
    /// <param name="contentState">The writable live content state, or <see langword="null"/> when reload is unavailable.</param>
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
        IContentReadiness? content = null,
        ContentReadinessState? contentState = null,
        IContentReloadSource? reloadSource = null,
        ServerTelemetry? telemetry = null,
        TimeProvider? timeProvider = null,
        ITickControl? tickControl = null,
        bool development = false)
    {
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _recovery = recovery;
        _authorization = authorization ?? new RoleAdminAuthorization();
        _logger = logger ?? NullLogger<AdminService>.Instance;
        _store = store;
        _bans = bans;
        _moderation = moderation;
        _teleports = teleports;
        _tickPersistence = tickPersistence;
        _content = content;
        _contentState = contentState;
        _reloadSource = reloadSource;
        _telemetry = telemetry;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _tickControl = tickControl;
        _development = development;
    }

    /// <inheritdoc />
    public async Task<Result<AdminCommandResult>> ExecuteAsync(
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
                    Result<AdminCommandResult>.Fail(AdminErrors.InvalidArgumentsError(message)),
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
                    Result<AdminCommandResult>.Fail(AdminErrors.InvalidArgumentsError(command.ArgumentError)),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var authorized = _authorization.Authorize(command);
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
                    Result<AdminCommandResult>.Fail(authorized.Error),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        using var activity = _telemetry?.StartAdminActivity(name, command.RequestedBy);

        Result<AdminCommandResult> result;
        try
        {
            result = await ExecuteAuthorizedAsync(name, command, cancellationToken).ConfigureAwait(false);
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
            result = Result<AdminCommandResult>.Fail(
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

    private async Task<Result<AdminCommandResult>> AuditFailureAwareAsync(
        AdminCommand command,
        AdminRole role,
        string outcome,
        string errorCode,
        Result<AdminCommandResult> result,
        CancellationToken cancellationToken)
    {
        Result audited = await AuditAsync(command, role, outcome, errorCode, cancellationToken).ConfigureAwait(false);
        if (audited.IsFailure && result.IsSuccess)
        {
            return Result<AdminCommandResult>.Fail(audited.Error);
        }

        return result;
    }

    private async Task<Result<AdminCommandResult>> ExecuteAuthorizedAsync(
        string name,
        AdminCommand command,
        CancellationToken cancellationToken)
    {
        switch (name.ToLowerInvariant())
        {
            case "status":
                return Result<AdminCommandResult>.Ok(Status());
            case "sessions":
                return Result<AdminCommandResult>.Ok(Sessions());
            case "reset-account":
                return await ResetAccountAsync(command, cancellationToken).ConfigureAwait(false);
            case "kick":
                return Kick(command);
            case "ban":
                return await BanAsync(command, cancellationToken).ConfigureAwait(false);
            case "unban":
                return await UnbanAsync(command, cancellationToken).ConfigureAwait(false);
            case "mute":
                return await MuteAsync(command, muted: true, cancellationToken).ConfigureAwait(false);
            case "unmute":
                return await MuteAsync(command, muted: false, cancellationToken).ConfigureAwait(false);
            case "teleport":
                return Teleport(command);
            case "announce":
                return await AnnounceAsync(command, cancellationToken).ConfigureAwait(false);
            case "save-all":
                return await SaveAllAsync(cancellationToken).ConfigureAwait(false);
            case "reload-content":
                return await ReloadContentAsync(cancellationToken).ConfigureAwait(false);
            case "pause":
                return await PauseAsync(cancellationToken).ConfigureAwait(false);
            case "resume":
                return Resume();
            case "step":
                return await StepAsync(command, cancellationToken).ConfigureAwait(false);
            default:
                return Result<AdminCommandResult>.Fail(AdminErrors.UnknownCommandError(command.Name));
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
        if (await FindAccountAsync(username, cancellationToken).ConfigureAwait(false) is { } account
            && CheckRank(command, account.Id, AdminPermissions.RoleFor(account.Access)) is { IsFailure: true } refused)
        {
            return Result<AdminCommandResult>.Fail(refused.Error);
        }

        var issued = await _recovery
            .IssueAdminResetTokenAsync(username, cancellationToken)
            .ConfigureAwait(false);
        if (issued.IsFailure)
        {
            return Result<AdminCommandResult>.Fail(issued.Error);
        }

        _logger.LogInformation(
            "Admin command reset-account for {Username} was requested by {Requester} and issued a reset token.",
            username,
            command.RequestedBy);

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["resetToken"] = issued.Value.ResetToken,
            ["expiresAt"] = issued.Value.ExpiresAt.ToString("O", CultureInfo.InvariantCulture),
        };
        return Result<AdminCommandResult>.Ok(
            new AdminCommandResult(
                $"Issued a single-use reset token for '{username}'. The player uses it to set a new password.",
                values));
    }

    private Result<AdminCommandResult> Kick(AdminCommand command)
    {
        if (command.Arguments.Count is < 1 or > 2 || string.IsNullOrWhiteSpace(command.Arguments[0]))
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.InvalidArgumentsError("Usage: kick <player> [reason]."));
        }

        var target = command.Arguments[0].Trim();
        var reason = command.Arguments.Count > 1 ? string.Join(' ', command.Arguments.Skip(1)).Trim() : string.Empty;
        var accountId = FindOnlineAccountId(target);
        var disconnected = 0;

        foreach (var actor in _sessions.Sessions)
        {
            if (MatchesKick(actor, target, accountId)
                && CheckRank(command, actor.AccountId, AdminPermissions.RoleFor(actor.AccessLevel)) is { IsFailure: true } refused)
            {
                return Result<AdminCommandResult>.Fail(refused.Error);
            }
        }

        foreach (var actor in _sessions.Sessions)
        {
            if (!MatchesKick(actor, target, accountId))
            {
                continue;
            }

            if (actor.State == SessionState.Closed || actor.HasDisconnected)
            {
                continue;
            }

            actor.RequestAbort(SessionCloseReason.Kicked);
            disconnected++;
        }

        if (disconnected == 0)
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.NotFoundError($"No online player matches '{target}'."));
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["target"] = target,
            ["disconnected"] = disconnected.ToString(CultureInfo.InvariantCulture),
        };
        if (reason.Length > 0)
        {
            values["reason"] = reason;
        }

        return Result<AdminCommandResult>.Ok(
            new AdminCommandResult($"Kicked {disconnected} session(s) matching '{target}'.", values));
    }

    private async Task<Result<AdminCommandResult>> BanAsync(
        AdminCommand command,
        CancellationToken cancellationToken)
    {
        if (command.Arguments.Count is < 1 or > 2 || string.IsNullOrWhiteSpace(command.Arguments[0]))
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.InvalidArgumentsError("Usage: ban <account|character|address> [reason]."));
        }

        if (_bans is null)
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.UnavailableError("Ban persistence is not configured."));
        }

        var rawTarget = command.Arguments[0].Trim();
        var resolved = await ResolveBanTargetAsync(rawTarget, cancellationToken).ConfigureAwait(false);
        if (resolved.IsFailure)
        {
            return Result<AdminCommandResult>.Fail(resolved.Error);
        }

        var ranked = await CheckRankAsync(command, resolved.Value, cancellationToken).ConfigureAwait(false);
        if (ranked.IsFailure)
        {
            return Result<AdminCommandResult>.Fail(ranked.Error);
        }

        var reason = command.Arguments.Count > 1
            ? string.Join(' ', command.Arguments.Skip(1)).Trim()
            : null;
        var stored = await _bans
            .BanAsync(resolved.Value.Kind, resolved.Value.Key, reason, command.RequestedBy, cancellationToken)
            .ConfigureAwait(false);
        if (stored.IsFailure)
        {
            return Result<AdminCommandResult>.Fail(stored.Error);
        }

        var disconnected = DisconnectBanned(resolved.Value);

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["kind"] = resolved.Value.Kind.ToString(),
            ["target"] = resolved.Value.Key,
            ["disconnected"] = disconnected.ToString(CultureInfo.InvariantCulture),
        };
        return Result<AdminCommandResult>.Ok(
            new AdminCommandResult(
                $"Banned {resolved.Value.Kind.ToString().ToLowerInvariant()} '{resolved.Value.Key}' and disconnected {disconnected} session(s).",
                values));
    }

    private async Task<Result<AdminCommandResult>> UnbanAsync(
        AdminCommand command,
        CancellationToken cancellationToken)
    {
        if (command.Arguments.Count != 1 || string.IsNullOrWhiteSpace(command.Arguments[0]))
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.InvalidArgumentsError("Usage: unban <account|character|address>."));
        }

        if (_bans is null)
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.UnavailableError("Ban persistence is not configured."));
        }

        var rawTarget = command.Arguments[0].Trim();
        var resolved = await ResolveBanTargetForUnbanAsync(rawTarget, cancellationToken).ConfigureAwait(false);
        if (resolved.IsFailure)
        {
            return Result<AdminCommandResult>.Fail(resolved.Error);
        }

        var removed = await _bans
            .UnbanAsync(resolved.Value.Kind, resolved.Value.Key, cancellationToken)
            .ConfigureAwait(false);
        if (removed.IsFailure)
        {
            return Result<AdminCommandResult>.Fail(
                removed.Error.Code == BanErrors.NotFound ? AdminErrors.NotFoundError(removed.Error.Message) : removed.Error);
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["kind"] = resolved.Value.Kind.ToString(),
            ["target"] = resolved.Value.Key,
        };
        return Result<AdminCommandResult>.Ok(
            new AdminCommandResult(
                $"Removed the {resolved.Value.Kind.ToString().ToLowerInvariant()} ban for '{resolved.Value.Key}'.",
                values));
    }

    private async Task<Result<AdminCommandResult>> MuteAsync(
        AdminCommand command,
        bool muted,
        CancellationToken cancellationToken)
    {
        if (command.Arguments.Count != 1 || string.IsNullOrWhiteSpace(command.Arguments[0]))
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.InvalidArgumentsError(muted ? "Usage: mute <player>." : "Usage: unmute <player>."));
        }

        if (_moderation is null)
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.UnavailableError("Moderation state is not configured."));
        }

        // An online character name first, as for kick; otherwise an account name, so a mute can be lifted
        // or applied while the player is away.
        var target = command.Arguments[0].Trim();
        var accountId = FindOnlineAccountId(target)
            ?? (await FindAccountAsync(target, cancellationToken).ConfigureAwait(false))?.Id;
        if (accountId is not { } id)
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.NotFoundError($"No online player or account matches '{target}'."));
        }

        var ranked = await CheckRankAsync(command, new BanTarget(BanKind.Account, id.ToString("D")), cancellationToken)
            .ConfigureAwait(false);
        if (ranked.IsFailure)
        {
            return Result<AdminCommandResult>.Fail(ranked.Error);
        }

        var wasMuted = _moderation.IsMuted(id);
        if (_store is not null)
        {
            await using var scope = await _store.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
            var account = await scope.Accounts.GetAsync(id, cancellationToken).ConfigureAwait(false);
            if (account.IsFailure)
            {
                return Result<AdminCommandResult>.Fail(
                    AdminErrors.PersistenceFailedError($"The account could not be read: {account.Error.Code}."));
            }

            wasMuted |= (account.Value.Status & AccountStatusPolicy.Muted) != 0;
            var status = muted
                ? (short)(account.Value.Status | AccountStatusPolicy.Muted)
                : (short)(account.Value.Status & ~AccountStatusPolicy.Muted);
            if (status != account.Value.Status)
            {
                var stored = await scope.Accounts
                    .UpdateAsync(
                        account.Value with { Status = status, UpdatedAt = _timeProvider.GetUtcNow() },
                        account.Value.Version,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (stored.IsFailure)
                {
                    return Result<AdminCommandResult>.Fail(
                        AdminErrors.PersistenceFailedError($"The mute could not be stored: {stored.Error.Code}."));
                }
            }
        }

        if (muted)
        {
            _moderation.Mute(id);
        }
        else
        {
            _moderation.Unmute(id);
            if (!wasMuted)
            {
                return Result<AdminCommandResult>.Fail(AdminErrors.NotFoundError($"'{target}' is not muted."));
            }
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["target"] = target,
            ["account"] = id.ToString("D"),
            ["muted"] = muted.ToString(CultureInfo.InvariantCulture),
        };
        return Result<AdminCommandResult>.Ok(
            new AdminCommandResult((muted ? "Muted " : "Unmuted ") + $"the account of '{target}'.", values));
    }

    /// <summary>Refuses a command against someone of an equal or higher role than the requester.</summary>
    private Result CheckRank(AdminCommand command, Guid targetAccountId, AdminRole targetRole)
    {
        var role = AdminPermissions.RoleFor(command.AccessLevel);
        return IsHost(command.RequestedBy)
            || role == AdminRole.Owner
            || targetAccountId == command.RequesterAccountId
            || role > targetRole
            ? Result.Ok()
            : Result.Fail(new Error(
                AdminErrors.Unauthorized,
                $"The requester is not allowed to run '{command.Name}' on a player of an equal or higher role."));
    }

    /// <summary>Checks rank against everyone a ban or mute target covers, online or stored.</summary>
    private async Task<Result> CheckRankAsync(
        AdminCommand command,
        BanTarget target,
        CancellationToken cancellationToken)
    {
        if (IsHost(command.RequestedBy))
        {
            return Result.Ok();
        }

        foreach (var actor in _sessions.Sessions)
        {
            if (!Covers(target, actor))
            {
                continue;
            }

            var online = CheckRank(command, actor.AccountId, AdminPermissions.RoleFor(actor.AccessLevel));
            if (online.IsFailure)
            {
                return online;
            }
        }

        if (_store is null || target.Kind == BanKind.Address)
        {
            return Result.Ok();
        }

        await using var scope = await _store.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var accountId = ParseTargetId(target.Key);
        if (target.Kind == BanKind.Character)
        {
            var character = await scope.Characters.GetAsync(accountId, cancellationToken).ConfigureAwait(false);
            if (character.IsFailure)
            {
                return character.Error.Code == PersistenceErrors.NotFound ? Result.Ok() : Result.Fail(character.Error);
            }

            accountId = character.Value.AccountId;
        }

        var account = await scope.Accounts.GetAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (account.IsFailure)
        {
            return account.Error.Code == PersistenceErrors.NotFound ? Result.Ok() : Result.Fail(account.Error);
        }

        return CheckRank(command, accountId, AdminPermissions.RoleFor(account.Value.Access));
    }

    private static bool Covers(BanTarget target, SessionActor actor) => target.Kind switch
    {
        BanKind.Account => actor.AccountId == ParseTargetId(target.Key),
        BanKind.Character => actor.CharacterId == ParseTargetId(target.Key),
        BanKind.Address => string.Equals(actor.RemoteAddress, target.Key, StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    private Result<AdminCommandResult> Teleport(AdminCommand command)
    {
        if (command.Arguments.Count != 4
            || string.IsNullOrWhiteSpace(command.Arguments[0])
            || !Guid.TryParse(command.Arguments[1], out var mapGuid)
            || mapGuid == Guid.Empty
            || !int.TryParse(command.Arguments[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var x)
            || !int.TryParse(command.Arguments[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var y)
            || x < 0
            || y < 0)
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.InvalidArgumentsError("Usage: teleport <player> <map> <x> <y>."));
        }

        if (_teleports is null)
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.UnavailableError("The teleport queue is not configured."));
        }

        var mapId = new CryBits.Core.Ids.MapId(mapGuid);
        var content = _content?.Snapshot;
        if (content is null || !content.Maps.TryGet(mapId, out var map))
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.InvalidArgumentsError($"The map '{mapGuid:D}' is not part of the live content."));
        }

        var tile = new CryBits.Core.Math.TilePosition(x, y);
        if (!map.Definition.Contains(tile))
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.InvalidArgumentsError($"The tile ({x}, {y}) is outside map '{mapGuid:D}'."));
        }

        if (!FreeMovementKernel.Fits(
                new MapWalls(new MapCatalogCollision(content.Maps), mapId),
                tile.ToWorldCenter(),
                CharacterBody.Box))
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.InvalidArgumentsError(
                    $"The destination tile ({x}, {y}) on map '{mapGuid:D}' is blocked."));
        }

        if (_world.FindZone(map.Definition.Zone) is null)
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.NotFoundError($"The zone '{map.Definition.Zone}' is not simulated."));
        }

        var target = command.Arguments[0].Trim();
        var accountId = FindOnlineAccountId(target);
        var queued = 0;

        foreach (var actor in _sessions.Sessions)
        {
            if (MatchesPlayer(actor, target, accountId)
                && CheckRank(command, actor.AccountId, AdminPermissions.RoleFor(actor.AccessLevel)) is { IsFailure: true } refused)
            {
                return Result<AdminCommandResult>.Fail(refused.Error);
            }
        }

        foreach (var actor in _sessions.Sessions)
        {
            if (!MatchesPlayer(actor, target, accountId)
                || actor.CharacterId == Guid.Empty
                || actor.AccountId == Guid.Empty
                || actor.State != SessionState.Active
                || actor.HasDisconnected)
            {
                continue;
            }

            if (_teleports.TryEnqueue(
                    new AdminTeleportRequest(actor.AccountId, actor.CharacterId, mapId, tile)))
            {
                queued++;
            }
        }

        if (queued == 0)
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.NotFoundError($"No active player matches '{target}'."));
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["target"] = target,
            ["map"] = mapGuid.ToString("D", CultureInfo.InvariantCulture),
            ["x"] = x.ToString(CultureInfo.InvariantCulture),
            ["y"] = y.ToString(CultureInfo.InvariantCulture),
            ["queued"] = queued.ToString(CultureInfo.InvariantCulture),
        };
        return Result<AdminCommandResult>.Ok(
            new AdminCommandResult(
                $"Queued teleport of {queued} character(s) to map '{mapGuid:D}' at ({x}, {y}); it applies at the next tick.",
                values));
    }

    private async Task<Result<AdminCommandResult>> AnnounceAsync(
        AdminCommand command,
        CancellationToken cancellationToken)
    {
        if (command.Arguments.Count == 0)
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.InvalidArgumentsError("Usage: announce <message>."));
        }

        var text = string.Join(' ', command.Arguments).Trim();
        if (text.Length == 0)
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.InvalidArgumentsError("An announcement message is required."));
        }

        if (text.StartsWith('@') && text.Length > 1 && _content?.Snapshot is { } content)
        {
            var localizationKey = new LocalizationKey(text[1..]);
            if (!localizationKey.IsEmpty)
            {
                // The content's fallback order ends at the key text itself, so a missing key shows the
                // key instead of a raw '@' prefix or an empty announcement.
                text = content.Localization.TryGet(localizationKey, out var localized)
                    ? localized
                    : localizationKey.Value;
            }
        }

        text = Sanitize(text);
        if (text.Length == 0 || Encoding.UTF8.GetByteCount(text) > FixedString256.Capacity)
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.InvalidArgumentsError(
                    $"An announcement must be 1 to {FixedString256.Capacity} UTF-8 bytes of text."));
        }

        var sent = 0;
        var payload = new System.Buffers.ArrayBufferWriter<byte>(128);
        if (!MessageRegistry.TryWrite(
                MessageIds.ChatMessage,
                new ChatMessage(0, CryBits.Contracts.Commands.ChatChannel.System, text, 0),
                payload))
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.InvalidArgumentsError("The announcement could not be encoded."));
        }

        foreach (var actor in _sessions.Sessions)
        {
            if (actor.State != SessionState.Active || actor.HasDisconnected)
            {
                continue;
            }

            try
            {
                await actor.Frames
                    .SendAsync(MessageIds.ChatMessage, MessageChannel.Control, payload.WrittenMemory, cancellationToken)
                    .ConfigureAwait(false);
                sent++;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException and not OperationCanceledException)
            {
                _logger.LogDebug(
                    exception,
                    "Announcing to session {SessionId} failed.",
                    actor.Id);
            }
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["delivered"] = sent.ToString(CultureInfo.InvariantCulture),
            ["message"] = text,
        };
        return Result<AdminCommandResult>.Ok(
            new AdminCommandResult($"Announced to {sent} session(s).", values));
    }

    private Result<AdminCommandResult>? RequireDevelopment()
    {
        if (!_development)
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.DevelopmentOnlyError("Pausing and stepping are only available on a development server."));
        }

        if (_tickControl is null)
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.UnavailableError("The development tick control is not available."));
        }

        return null;
    }

    private async Task<Result<AdminCommandResult>> PauseAsync(CancellationToken cancellationToken)
    {
        if (RequireDevelopment() is { } refused)
        {
            return refused;
        }

        await _tickControl!.PauseAsync(cancellationToken).ConfigureAwait(false);
        return Result<AdminCommandResult>.Ok(
            new AdminCommandResult(
                "Development server paused.",
                new Dictionary<string, string>
                {
                    ["tick"] = _tickControl.LastTick.Value.ToString(CultureInfo.InvariantCulture),
                }));
    }

    private Result<AdminCommandResult> Resume()
    {
        if (RequireDevelopment() is { } refused)
        {
            return refused;
        }

        _tickControl!.Resume();
        return Result<AdminCommandResult>.Ok(
            new AdminCommandResult(
                "Development server resumed.",
                new Dictionary<string, string>
                {
                    ["tick"] = _tickControl.LastTick.Value.ToString(CultureInfo.InvariantCulture),
                }));
    }

    private async Task<Result<AdminCommandResult>> StepAsync(
        AdminCommand command,
        CancellationToken cancellationToken)
    {
        if (RequireDevelopment() is { } refused)
        {
            return refused;
        }

        if (command.Arguments.Count != 1 ||
            !int.TryParse(
                command.Arguments[0],
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var ticks) ||
            ticks <= 0)
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.InvalidArgumentsError("Give the positive number of ticks to step: step <ticks>."));
        }

        var last = await _tickControl!.StepAsync(ticks, cancellationToken).ConfigureAwait(false);
        return Result<AdminCommandResult>.Ok(
            new AdminCommandResult(
                "Development server stepped.",
                new Dictionary<string, string>
                {
                    ["ticks"] = ticks.ToString(CultureInfo.InvariantCulture),
                    ["tick"] = last.Value.ToString(CultureInfo.InvariantCulture),
                }));
    }

    private async Task<Result<AdminCommandResult>> SaveAllAsync(CancellationToken cancellationToken)
    {
        if (_tickPersistence is null)
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.UnavailableError("Character persistence is not configured."));
        }

        var snapshots = new List<CharacterSnapshot>();
        var seen = new HashSet<Guid>();

        foreach (var actor in _sessions.Sessions)
        {
            var character = actor.Character;
            if (character is null
                || actor.State is SessionState.Closed or SessionState.Draining
                || actor.HasDisconnected
                || !seen.Add(character.Spawn.CharacterId))
            {
                continue;
            }

            snapshots.Add(character);
        }

        if (snapshots.Count == 0)
        {
            return Result<AdminCommandResult>.Ok(
                new AdminCommandResult(
                    "No active characters to save.",
                    new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["requested"] = "0",
                        ["rejected"] = "0",
                    }));
        }

        var saved = await _tickPersistence
            .SaveAllAsync(snapshots, SaveAllTimeout, cancellationToken)
            .ConfigureAwait(false);
        if (!saved.Flushed)
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.SaveFailedError(
                    $"Saved {saved.Requested - saved.Rejected} of {saved.Requested} character snapshot(s) before the deadline; {saved.Pending} still pending."));
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["requested"] = saved.Requested.ToString(CultureInfo.InvariantCulture),
            ["rejected"] = saved.Rejected.ToString(CultureInfo.InvariantCulture),
        };
        return Result<AdminCommandResult>.Ok(
            new AdminCommandResult(
                $"Saved {saved.Requested - saved.Rejected} character snapshot(s).",
                values));
    }

    private async Task<Result<AdminCommandResult>> ReloadContentAsync(CancellationToken cancellationToken)
    {
        if (_contentState is null || _reloadSource is null)
        {
            return Result<AdminCommandResult>.Fail(
                AdminErrors.ReloadUnavailableError("Content reload is not configured."));
        }

        var previous = _contentState.ContentRevision;
        var loaded = await _reloadSource.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result<AdminCommandResult>.Fail(
                loaded.Error.Code == AdminErrors.ReloadUnavailable
                    ? loaded.Error
                    : AdminErrors.ReloadFailedError(loaded.Error.Message));
        }

        _contentState.Publish(loaded.Value);
        var current = _contentState.ContentRevision;
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["previousRevision"] = previous.Value.ToString("D", CultureInfo.InvariantCulture),
            ["revision"] = current.Value.ToString("D", CultureInfo.InvariantCulture),
            ["contentReady"] = _contentState.IsContentReady.ToString(CultureInfo.InvariantCulture),
            ["changed"] = (!previous.Equals(current)).ToString(CultureInfo.InvariantCulture),
        };
        return Result<AdminCommandResult>.Ok(
            new AdminCommandResult(
                $"Reloaded content revision '{current.Value:D}'; it becomes visible to zones at the next tick boundary.",
                values));
    }

    private AdminCommandResult Status()
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["sessions"] = _sessions.Count.ToString(CultureInfo.InvariantCulture),
            ["contentReady"] = _world.IsContentReady.ToString(CultureInfo.InvariantCulture),
            ["contentRevision"] = _world.ContentRevision.Value.ToString("D", CultureInfo.InvariantCulture),
        };

        return new AdminCommandResult("Server status.", values);
    }

    private AdminCommandResult Sessions() =>
        new(
            $"{_sessions.Count} active session(s).",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["count"] = _sessions.Count.ToString(CultureInfo.InvariantCulture),
            });

    private int DisconnectBanned(BanTarget target)
    {
        var disconnected = 0;
        Guid accountId;
        Guid characterId;
        switch (target.Kind)
        {
            case BanKind.Account:
                accountId = ParseTargetId(target.Key);
                characterId = Guid.Empty;
                break;
            case BanKind.Character:
                accountId = Guid.Empty;
                characterId = ParseTargetId(target.Key);
                break;
            default:
                accountId = Guid.Empty;
                characterId = Guid.Empty;
                break;
        }

        foreach (var actor in _sessions.Sessions)
        {
            if (actor.State == SessionState.Closed || actor.HasDisconnected)
            {
                continue;
            }

            var matches = target.Kind switch
            {
                BanKind.Account => actor.AccountId == accountId,
                BanKind.Character => actor.CharacterId == characterId,
                BanKind.Address => string.Equals(
                    actor.RemoteAddress,
                    target.Key,
                    StringComparison.OrdinalIgnoreCase),
                _ => false,
            };
            if (!matches)
            {
                continue;
            }

            actor.RequestAbort(SessionCloseReason.Banned);
            disconnected++;
        }

        return disconnected;
    }

    private async Task<Result<BanTarget>> ResolveBanTargetAsync(
        string raw,
        CancellationToken cancellationToken)
    {
        var (forcedKind, value) = SplitKind(raw);
        if (value.Length == 0)
        {
            return Result<BanTarget>.Fail(AdminErrors.InvalidArgumentsError("A ban target is required."));
        }

        if (forcedKind == BanKind.Address || (forcedKind is null && IPAddress.TryParse(value, out _)))
        {
            return Result<BanTarget>.Ok(new BanTarget(BanKind.Address, BanService.Normalize(BanKind.Address, value)));
        }

        if (forcedKind == BanKind.Character)
        {
            if (TryFindOnlineCharacter(value, out var characterId))
            {
                return Result<BanTarget>.Ok(new BanTarget(BanKind.Character, characterId.ToString("D")));
            }

            if (Guid.TryParse(value, out var parsedCharacter) && parsedCharacter != Guid.Empty)
            {
                return Result<BanTarget>.Ok(new BanTarget(BanKind.Character, parsedCharacter.ToString("D")));
            }

            return Result<BanTarget>.Fail(
                AdminErrors.NotFoundError($"No character matches '{value}'."));
        }

        // Unprefixed, an online character name wins, as for kick: it is the name players see. "account:"
        // names an account only.
        if (forcedKind is null && FindOnlineAccountId(value) is { } online)
        {
            return Result<BanTarget>.Ok(new BanTarget(BanKind.Account, online.ToString("D")));
        }

        if (forcedKind is null or BanKind.Account)
        {
            if (forcedKind == BanKind.Account && Guid.TryParse(value, out var explicitId) && explicitId != Guid.Empty)
            {
                return Result<BanTarget>.Ok(new BanTarget(BanKind.Account, explicitId.ToString("D")));
            }

            var account = await FindAccountAsync(value, cancellationToken).ConfigureAwait(false);
            if (account is not null)
            {
                return Result<BanTarget>.Ok(new BanTarget(BanKind.Account, account.Id.ToString("D")));
            }

            if (Guid.TryParse(value, out var guid) && guid != Guid.Empty)
            {
                return Result<BanTarget>.Ok(new BanTarget(BanKind.Account, guid.ToString("D")));
            }
        }

        return Result<BanTarget>.Fail(
            AdminErrors.NotFoundError($"No account, character or address matches '{value}'."));
    }

    private async Task<Result<BanTarget>> ResolveBanTargetForUnbanAsync(
        string raw,
        CancellationToken cancellationToken)
    {
        var (forcedKind, value) = SplitKind(raw);
        if (value.Length == 0)
        {
            return Result<BanTarget>.Fail(AdminErrors.InvalidArgumentsError("An unban target is required."));
        }

        if (forcedKind == BanKind.Address || (forcedKind is null && IPAddress.TryParse(value, out _)))
        {
            return Result<BanTarget>.Ok(new BanTarget(BanKind.Address, BanService.Normalize(BanKind.Address, value)));
        }

        if (forcedKind == BanKind.Character)
        {
            if (TryFindOnlineCharacter(value, out var characterId))
            {
                return Result<BanTarget>.Ok(new BanTarget(BanKind.Character, characterId.ToString("D")));
            }

            return Guid.TryParse(value, out var parsedCharacter) && parsedCharacter != Guid.Empty
                ? Result<BanTarget>.Ok(new BanTarget(BanKind.Character, parsedCharacter.ToString("D")))
                : Result<BanTarget>.Fail(AdminErrors.NotFoundError($"No character matches '{value}'."));
        }

        if (forcedKind == BanKind.Account && Guid.TryParse(value, out var explicitId) && explicitId != Guid.Empty)
        {
            return Result<BanTarget>.Ok(new BanTarget(BanKind.Account, explicitId.ToString("D")));
        }

        var account = await FindAccountAsync(value, cancellationToken).ConfigureAwait(false);
        if (account is not null)
        {
            return Result<BanTarget>.Ok(new BanTarget(BanKind.Account, account.Id.ToString("D")));
        }

        var online = FindOnlineAccountId(value);
        if (online is { } onlineAccount && onlineAccount != Guid.Empty)
        {
            return Result<BanTarget>.Ok(new BanTarget(BanKind.Account, onlineAccount.ToString("D")));
        }

        if (Guid.TryParse(value, out var guid) && guid != Guid.Empty)
        {
            return Result<BanTarget>.Ok(new BanTarget(BanKind.Account, guid.ToString("D")));
        }

        return Result<BanTarget>.Fail(
            AdminErrors.NotFoundError($"No account or address matches '{value}'."));
    }

    private static (BanKind? Kind, string Value) SplitKind(string raw)
    {
        var colon = raw.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0)
        {
            return (null, raw.Trim());
        }

        var prefix = raw[..colon];
        var value = raw[(colon + 1)..].Trim();
        if (prefix.Equals("account", StringComparison.OrdinalIgnoreCase))
        {
            return (BanKind.Account, value);
        }

        if (prefix.Equals("character", StringComparison.OrdinalIgnoreCase))
        {
            return (BanKind.Character, value);
        }

        if (prefix.Equals("address", StringComparison.OrdinalIgnoreCase))
        {
            return (BanKind.Address, value);
        }

        return (null, raw.Trim());
    }

    private bool MatchesKick(SessionActor actor, string target, Guid? accountId) =>
        MatchesPlayer(actor, target, accountId)
        || string.Equals(actor.Id.Value.ToString("D"), target, StringComparison.OrdinalIgnoreCase);

    private bool MatchesPlayer(SessionActor actor, string target, Guid? accountId)
    {
        var name = actor.Character?.Record.NameDisplay;
        if (!string.IsNullOrEmpty(name) && string.Equals(name, target, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return accountId is { } id && actor.AccountId == id;
    }

    private bool TryFindOnlineCharacter(string target, out Guid characterId)
    {
        foreach (var actor in _sessions.Sessions)
        {
            var name = actor.Character?.Record.NameDisplay;
            if (!string.IsNullOrEmpty(name)
                && string.Equals(name, target, StringComparison.OrdinalIgnoreCase)
                && actor.CharacterId != Guid.Empty)
            {
                characterId = actor.CharacterId;
                return true;
            }
        }

        characterId = Guid.Empty;
        return false;
    }

    private Guid? FindOnlineAccountId(string target)
    {
        foreach (var actor in _sessions.Sessions)
        {
            if (actor.AccountId == Guid.Empty)
            {
                continue;
            }

            var name = actor.Character?.Record.NameDisplay;
            if (!string.IsNullOrEmpty(name) && string.Equals(name, target, StringComparison.OrdinalIgnoreCase))
            {
                return actor.AccountId;
            }
        }

        return null;
    }

    private async Task<AccountRecord?> FindAccountAsync(string username, CancellationToken cancellationToken)
    {
        if (_store is null || string.IsNullOrWhiteSpace(username))
        {
            return null;
        }

        var normalized = NameRules.Normalize(username);
        await using var scope = await _store.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var found = await scope.Accounts
            .FindByNormalizedUsernameAsync(normalized, cancellationToken)
            .ConfigureAwait(false);
        return found.IsSuccess ? found.Value : null;
    }

    private static Guid ParseTargetId(string value) =>
        Guid.TryParse(value, out var parsed) ? parsed : Guid.Empty;

    private static string Sanitize(string text)
    {
        var builder = new StringBuilder(text.Length);
        var pendingSpace = false;
        foreach (var character in text)
        {
            if (char.IsControl(character) || char.IsWhiteSpace(character))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(character);
        }

        return builder.ToString();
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

    private readonly record struct BanTarget(BanKind Kind, string Key);
}
