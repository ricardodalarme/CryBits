using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Server.Admin;
using CryBits.Server.Characters;
using CryBits.Server.Ingress;
using CryBits.Server.Observability;
using CryBits.Server.Options;
using CryBits.Server.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Buffers;

namespace CryBits.Server.Sessions;

/// <summary>
/// The one drain of a session: pending messages are discarded, every step runs once, and the session
/// closes even when the drain is cancelled.
/// </summary>
internal sealed class SessionDrain : IDisposable
{
    private readonly IServerClock _clock;
    private readonly ISessionDrainSteps _drainSteps;
    private readonly ILogger<SessionActor> _logger;
    private readonly SessionInbox _inbox;
    private readonly SessionStateMachine _machine;
    private readonly SessionCloser _closer;
    private readonly SessionEntry _entry;
    private readonly ObserverState _observer;
    private readonly SemaphoreSlim _processGate;
    private readonly SemaphoreSlim _readGate;
    private readonly Lock _drainSync = new();
    private Task? _drainTask;
    private CancellationTokenSource? _drainCancellation;
    private int _drainRan;

    public SessionDrain(
        SessionId id,
        IServerClock clock,
        ISessionDrainSteps drainSteps,
        ILogger<SessionActor> logger,
        SessionInbox inbox,
        SessionStateMachine machine,
        SessionCloser closer,
        SessionEntry entry,
        ObserverState observer,
        SemaphoreSlim processGate,
        SemaphoreSlim readGate)
    {
        Id = id;
        _clock = clock;
        _drainSteps = drainSteps;
        _logger = logger;
        _inbox = inbox;
        _machine = machine;
        _closer = closer;
        _entry = entry;
        _observer = observer;
        _processGate = processGate;
        _readGate = readGate;
    }

    private SessionId Id { get; }

    private SessionState State => _machine.State;

    /// <summary>Whether the drain already started, after which the character is frozen.</summary>
    public bool HasRun => Volatile.Read(ref _drainRan) != 0;

    public void Dispose() => _drainCancellation?.Dispose();

    /// <summary>Starts a graceful drain, or joins the drain already in progress.</summary>
    /// <param name="reason">Why the session is draining.</param>
    /// <param name="cancellationToken">Cancels the drain steps.</param>
    /// <returns>A task that completes when the session is closed.</returns>
    /// <remarks>
    /// Every caller's cancellation token is linked into the one drain, so a shutdown deadline can cancel
    /// a drain that another caller started earlier. The drain still closes the transport and reaches the
    /// terminal state when cancelled.
    /// </remarks>
    public ValueTask DrainAsync(SessionCloseReason reason, CancellationToken cancellationToken = default)
    {
        Task drain;
        lock (_drainSync)
        {
            if (_drainTask is null)
            {
                _drainCancellation = new CancellationTokenSource();
                if (cancellationToken.CanBeCanceled)
                {
                    cancellationToken.Register(static state => CancelDrain((CancellationTokenSource)state!), _drainCancellation);
                }

                _drainTask = DrainSerializedAsync(reason, _drainCancellation.Token);
            }
            else if (cancellationToken.CanBeCanceled)
            {
                cancellationToken.Register(static state => CancelDrain((CancellationTokenSource)state!), _drainCancellation);
            }

            drain = _drainTask;
        }

        return new ValueTask(drain);
    }

    /// <summary>Waits for the drain to finish.</summary>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>A task that completes when the session is closed.</returns>
    public async ValueTask WaitForDrainAsync(CancellationToken cancellationToken = default)
    {
        Task? drain;
        lock (_drainSync)
        {
            drain = _drainTask;
        }

        if (drain is not null)
        {
            await drain.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task DrainSerializedAsync(SessionCloseReason reason, CancellationToken cancellationToken)
    {
        try
        {
            await _processGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // A caller canceled before the gate was acquired. The session still has to reach the terminal
            // state and arm the drain guard so a late attach or projection is rejected.
            _inbox.Complete();
            Volatile.Write(ref _drainRan, 1);
            _closer.RecordCloseReason(reason);
            _machine.Apply(SessionTrigger.Close, _clock.NowMilliseconds);
            await _closer.FinishCloseAsync(reason, CancellationToken.None).ConfigureAwait(false);
            return;
        }

        try
        {
            await DrainCoreLockedAsync(reason, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _processGate.Release();
        }
    }

    private async Task DrainCoreLockedAsync(SessionCloseReason reason, CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _drainRan) != 0)
        {
            if (State != SessionState.Closed)
            {
                await _closer.FinishCloseAsync(reason, CancellationToken.None).ConfigureAwait(false);
            }

            return;
        }

        Volatile.Write(ref _drainRan, 1);
        _inbox.Complete();

        // Discard anything already queued; a drain never applies a command or state trigger. The read gate
        // is taken after completion so a blocked reader wakes, releases, and the queue can be drained.
        await _readGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            while (_inbox.TryDequeue(out _))
            {
            }
        }
        finally
        {
            _readGate.Release();
        }

        if (State != SessionState.Draining)
        {
            _machine.Apply(SessionTrigger.BeginDrain, _clock.NowMilliseconds);
        }

        var context = new SessionDrainContext(Id, reason, _entry.AccountId, _entry.Character, _observer);
        using var deadline = CreateDrainDeadline(cancellationToken);

        try
        {
            await RunDrainStepAsync(
                    "stop commands",
                    () => _drainSteps.StopCommandsAsync(context, deadline.Token))
                .ConfigureAwait(false);
            await RunDrainStepAsync(
                    "enqueue character snapshot",
                    () => _drainSteps.EnqueueCharacterSnapshotAsync(context, deadline.Token))
                .ConfigureAwait(false);
            await RunDrainStepAsync(
                    "release aliases",
                    () => _drainSteps.ReleaseAliasesAsync(context, deadline.Token))
                .ConfigureAwait(false);
            await RunDrainStepAsync(
                    "leave party",
                    () => _drainSteps.LeavePartyAsync(context, deadline.Token))
                .ConfigureAwait(false);
            await RunDrainStepAsync(
                    "cancel trade",
                    () => _drainSteps.CancelTradeAsync(context, deadline.Token))
                .ConfigureAwait(false);
        }
        finally
        {
            _observer.Release();
            _closer.RecordCloseReason(reason);
            _machine.Apply(SessionTrigger.DrainCompleted, _clock.NowMilliseconds);
            await _closer.FinishCloseAsync(reason, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private static void CancelDrain(CancellationTokenSource cancellation)
    {
        try
        {
            cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The drain already finished and its lifetime was released.
        }
    }

    private CancellationTokenSource CreateDrainDeadline(CancellationToken cancellationToken)
    {
        var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (_machine.Deadline == long.MaxValue)
        {
            return linked;
        }

        var remaining = _machine.Deadline - _clock.NowMilliseconds;
        linked.CancelAfter(remaining <= 0 ? 0 : (int)Math.Min(remaining, int.MaxValue));
        return linked;
    }

    private async ValueTask RunDrainStepAsync(string name, Func<ValueTask> step)
    {
        try
        {
            await step().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogError(
                exception,
                "Drain step {DrainStep} failed for session {SessionId}.",
                name,
                Id);
        }
    }
}
