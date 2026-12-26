using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Server.Characters;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Sessions;

/// <summary>
/// The immutable facts a drain needs.
/// </summary>
/// <param name="SessionId">The session identity.</param>
/// <param name="Reason">Why the session is draining.</param>
/// <param name="AccountId">The authenticated account, or <see cref="Guid.Empty"/> before login.</param>
/// <param name="Character">The loaded character, or <see langword="null"/> when none was selected.</param>
/// <param name="Observer">The session's observer state.</param>
public sealed record SessionDrainContext(
    SessionId SessionId,
    SessionCloseReason Reason,
    Guid AccountId,
    SessionCharacter? Character,
    ObserverState Observer)
{
    /// <summary>The character identity, or <see cref="Guid.Empty"/> when none was selected.</summary>
    public Guid CharacterId => Character?.CharacterId ?? Guid.Empty;
}

/// <summary>
/// The ordered drain steps of one session.
/// </summary>
/// <remarks>
/// The actor calls the steps in declaration order: stop commands, flush the character snapshot, release
/// aliases and reservations. Transport close and the terminal transition
/// happen after the steps, so a command cannot arrive between the flush and the close.
/// </remarks>
public interface ISessionDrainSteps
{
    /// <summary>Stops accepting commands for the session.</summary>
    /// <param name="context">The drain facts.</param>
    /// <param name="cancellationToken">Cancels the step.</param>
    /// <returns>A task that completes when ingress is closed.</returns>
    ValueTask StopCommandsAsync(SessionDrainContext context, CancellationToken cancellationToken = default);

    /// <summary>Queues the loaded character's snapshot for durable storage.</summary>
    /// <param name="context">The drain facts.</param>
    /// <param name="cancellationToken">Cancels the step.</param>
    /// <returns>A task that completes when the snapshot is queued.</returns>
    /// <remarks>
    /// This step enqueues only. Durability is owned by the persistence worker, whose shutdown flush is
    /// awaited by the runtime; the drain must not block on database I/O.
    /// </remarks>
    ValueTask EnqueueCharacterSnapshotAsync(SessionDrainContext context, CancellationToken cancellationToken = default);

    /// <summary>Releases the session facts, including the visitor's zone and acknowledgements.</summary>
    /// <param name="context">The drain facts.</param>
    /// <param name="cancellationToken">Cancels the step.</param>
    /// <returns>A task that completes when reservations are released.</returns>
    /// <remarks>
    /// The tick-side chunks and aliases are owned by the interest manager, not this state; the
    /// composition that drains the session also unregisters the observer, which retires them.
    /// </remarks>
    ValueTask ReleaseAliasesAsync(SessionDrainContext context, CancellationToken cancellationToken = default);
}

/// <summary>
/// The production drain sequence over the character service.
/// </summary>
/// <remarks>
/// The job is enqueue-only: the actor's drain hands the snapshot to the persistence worker and never
/// awaits a database write. A failed enqueue is logged and counted; the alias must still be released when
/// storage is degraded. A character keeps its party: it is marked offline by the tick that removes it.
/// </remarks>
public sealed class SessionDrainer : ISessionDrainSteps
{
    private readonly ICharacterSessionPersistence _characters;
    private readonly CryBits.Server.Observability.ServerMetrics? _metrics;
    private readonly Microsoft.Extensions.Logging.ILogger<SessionDrainer> _logger;

    /// <summary>Creates the drainer.</summary>
    /// <param name="characters">The character snapshot sink.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="metrics">The metrics recorder, or <see langword="null"/> when none is configured.</param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    public SessionDrainer(
        ICharacterSessionPersistence characters,
        Microsoft.Extensions.Logging.ILogger<SessionDrainer> logger,
        CryBits.Server.Observability.ServerMetrics? metrics = null)
    {
        _characters = characters ?? throw new ArgumentNullException(nameof(characters));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _metrics = metrics;
    }

    /// <inheritdoc />
    public ValueTask StopCommandsAsync(SessionDrainContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public async ValueTask EnqueueCharacterSnapshotAsync(
        SessionDrainContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Character is null)
        {
            return;
        }

        var result = await _characters.EnqueueAsync(context.Character, cancellationToken).ConfigureAwait(false);
        if (result.IsFailure)
        {
            _metrics?.PersistenceFailure();
            _logger.LogError(
                "Enqueueing character {CharacterId} during drain failed with {ErrorCode}.",
                context.CharacterId,
                result.Error.Code);
        }
    }

    /// <inheritdoc />
    public ValueTask ReleaseAliasesAsync(SessionDrainContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Observer.Release();
        return ValueTask.CompletedTask;
    }
}
