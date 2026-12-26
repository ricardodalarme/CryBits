using CryBits.Server.Persistence;
using CryBits.Gameplay.Server.Variables;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Variables;

/// <summary>
/// Restores world-scope variables on server startup and flushes dirty snapshots off the tick thread
/// periodically and on graceful shutdown.
/// </summary>
public sealed class WorldVariablePersistenceService : IHostedService, IAsyncDisposable
{
    /// <summary>The primary scope key used for the server's world-scope variables.</summary>
    public const string DefaultScopeKey = "world";

    private readonly VariableStore _variables;
    private readonly IPersistenceStoreFactory _stores;
    private readonly ILogger<WorldVariablePersistenceService> _logger;
    private readonly TimeSpan _flushInterval;
    private readonly TimeProvider _clock;

    private CancellationTokenSource? _cts;
    private Task? _loop;
    private long _persistedRevision;
    private bool _corruptStatePreserved;

    /// <summary>Creates the world variable persistence service.</summary>
    public WorldVariablePersistenceService(
        VariableStore variables,
        IPersistenceStoreFactory stores,
        ILogger<WorldVariablePersistenceService> logger,
        TimeSpan? flushInterval = null,
        TimeProvider? clock = null)
    {
        _variables = variables ?? throw new ArgumentNullException(nameof(variables));
        _stores = stores ?? throw new ArgumentNullException(nameof(stores));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _flushInterval = flushInterval ?? TimeSpan.FromSeconds(2);
        _clock = clock ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await RestoreAsync(cancellationToken).ConfigureAwait(false);
        _persistedRevision = _variables.WorldRevision;

        _cts = new CancellationTokenSource();
        _loop = RunLoopAsync(_cts.Token);
    }

    /// <inheritdoc />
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
            catch (OperationCanceledException)
            {
            }
        }

        await FlushIfDirtyAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Flushes world variables to persistence if any changed since the last flush.</summary>
    public async Task FlushIfDirtyAsync(CancellationToken cancellationToken = default)
    {
        if (_corruptStatePreserved)
        {
            return;
        }

        var (revision, json) = _variables.CaptureWorldSnapshot();
        if (revision == _persistedRevision)
        {
            return;
        }

        await using var scope = await _stores.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        await scope.WorldVariables.SaveAsync(DefaultScopeKey, json, _clock.GetUtcNow(), cancellationToken)
            .ConfigureAwait(false);
        _persistedRevision = revision;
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
        var record = await scope.WorldVariables.GetAsync(DefaultScopeKey, cancellationToken).ConfigureAwait(false);
        if (record is null || string.IsNullOrWhiteSpace(record.StateJson))
        {
            return;
        }

        if (!_variables.TryImportWorldJson(record.StateJson))
        {
            _corruptStatePreserved = true;
            _logger.LogError(
                "Could not restore world variables from persisted state version {Version}; preserving existing database row without overwriting.",
                record.Version);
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
                    await FlushIfDirtyAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to flush world variables; will retry on next interval.");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }
}
