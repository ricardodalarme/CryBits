using CryBits.Simulation.State;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Saving;

/// <summary>
/// Stores the state that belongs to no entity: loads it before the world ticks, then saves what changed.
/// </summary>
/// <remarks>
/// It only reads the text the tick thread captured, so it never touches state a tick is changing. A stored row
/// that cannot be read is logged and left untouched.
/// </remarks>
public sealed class SavedStateService : IHostedService, IAsyncDisposable
{
    private static readonly TimeSpan DefaultFlushInterval = TimeSpan.FromSeconds(2);

    private readonly SavedStates _states;
    private readonly IPersistenceStoreFactory _stores;
    private readonly ILogger<SavedStateService> _logger;
    private volatile bool _failing;
    private readonly TimeSpan _flushInterval;
    private readonly TimeProvider _clock;
    private readonly Dictionary<string, long> _persisted = [with(StringComparer.Ordinal)];
    private readonly HashSet<string> _unreadable = [with(StringComparer.Ordinal)];
    private CancellationTokenSource? _cts;
    private Task? _loop;

    /// <summary>Creates the service.</summary>
    /// <param name="states">The states of the world.</param>
    /// <param name="stores">The persistence scope factory.</param>
    /// <param name="logger">The diagnostic logger.</param>
    /// <param name="flushInterval">How often changes are saved while the server runs.</param>
    /// <param name="clock">The clock of the save loop.</param>
    public SavedStateService(
        SavedStates states,
        IPersistenceStoreFactory stores,
        ILogger<SavedStateService> logger,
        TimeSpan? flushInterval = null,
        TimeProvider? clock = null
    )
    {
        _states = states ?? throw new ArgumentNullException(nameof(states));
        _stores = stores ?? throw new ArgumentNullException(nameof(stores));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _flushInterval = flushInterval ?? DefaultFlushInterval;
        _clock = clock ?? TimeProvider.System;
    }

    /// <summary>Whether the last periodic save of the world's state failed.</summary>
    public bool IsFailing => _failing;

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await RestoreAsync(cancellationToken).ConfigureAwait(false);

        _cts = new CancellationTokenSource();
        _loop = RunLoopAsync(_cts.Token);
    }

    /// <inheritdoc />
    /// <remarks>The tick loop has stopped by now, so the last changes are captured here.</remarks>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_cts is not null)
        {
            await _cts.CancelAsync().ConfigureAwait(false);
        }

        if (_loop is not null)
        {
            try
            {
                await _loop.ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
        }

        _states.Capture();
        await FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Saves every captured state that changed since it was last saved.</summary>
    /// <param name="cancellationToken">Cancels the database calls.</param>
    public async Task FlushAsync(CancellationToken cancellationToken = default)
    {
        foreach (var value in _states.Values)
        {
            if (
                _unreadable.Contains(value.Key)
                || (_persisted.TryGetValue(value.Key, out var saved) && saved == value.Revision)
            )
            {
                continue;
            }

            await using var scope = await _stores.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
            await scope
                .WorldVariables.SaveAsync(value.Key, value.Data, _clock.GetUtcNow(), cancellationToken)
                .ConfigureAwait(false);
            _persisted[value.Key] = value.Revision;
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        _cts?.Dispose();
        return ValueTask.CompletedTask;
    }

    private async Task RestoreAsync(CancellationToken cancellationToken)
    {
        await using var scope = await _stores.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        foreach (var key in _states.Values.Select(static value => value.Key).ToArray())
        {
            var record = await scope.WorldVariables.GetAsync(key, cancellationToken).ConfigureAwait(false);
            if (record is null || string.IsNullOrWhiteSpace(record.StateJson))
            {
                continue;
            }

            if (!_states.TryRead(key, record.StateJson))
            {
                _ = _unreadable.Add(key);
                _logger.LogError(
                    "Could not restore the saved state {Key} from version {Version}; the database row is kept as it is.",
                    key,
                    record.Version
                );
            }
        }

        // What was just read is already stored.
        foreach (var value in _states.Values)
        {
            _persisted[value.Key] = value.Revision;
        }
    }

    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_flushInterval, _clock);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    await FlushAsync(cancellationToken).ConfigureAwait(false);
                    _failing = false;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _failing = true;
                    _logger.LogWarning(ex, "Failed to save the world's state; will retry on next interval.");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }
}
