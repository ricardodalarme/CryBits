using CryBits.Server.Options;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CryBits.Server.Operations;

/// <summary>
/// Runs the automatic backups: one before serving when the version or game folder changed, then every
/// configured number of hours while people play.
/// </summary>
/// <remarks>
/// The version check completes in <see cref="StartAsync"/> so the server does not start with unbacked-up
/// old data when a new engine or game build is deployed. A failure to back up is recorded for health and
/// logged; it never prevents the server from starting unless an operator asked for a backup explicitly
/// (the migration command). The periodic loop runs on the background thread, never on the tick.
/// </remarks>
public sealed class BackupScheduler : IHostedService, IAsyncDisposable
{
    private readonly ServerBackupService _backups;
    private readonly ServerOptions _options;
    private readonly ILogger<BackupScheduler> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly CancellationTokenSource _lifetime = new();
    private Task? _loop;

    /// <summary>Creates the scheduler.</summary>
    /// <param name="backups">The backup service.</param>
    /// <param name="options">The server options.</param>
    /// <param name="logger">The logger, or <see langword="null"/> for a null logger.</param>
    /// <param name="timeProvider">The clock used for the interval, or <see langword="null"/> for the system clock.</param>
    /// <exception cref="ArgumentNullException"><paramref name="backups"/> or <paramref name="options"/> is <see langword="null"/>.</exception>
    public BackupScheduler(
        ServerBackupService backups,
        ServerOptions options,
        ILogger<BackupScheduler>? logger = null,
        TimeProvider? timeProvider = null
    )
    {
        _backups = backups ?? throw new ArgumentNullException(nameof(backups));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? NullLogger<BackupScheduler>.Instance;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_options.Backup.Enabled)
        {
            return;
        }

        try
        {
            var result = await _backups.EnsureVersionBackupAsync(cancellationToken).ConfigureAwait(false);
            if (result.IsFailure)
            {
                _logger.LogWarning(
                    "The pre-version backup failed with {ErrorCode}: {Message}; the server keeps running and health reports the problem.",
                    result.Error.Code,
                    result.Error.Message
                );
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogError(exception, "The pre-version backup threw; the server keeps running.");
        }

        _loop = RunAsync(_lifetime.Token);
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _lifetime.CancelAsync().ConfigureAwait(false);
        if (_loop is not null)
        {
            try
            {
                await _loop.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Shutdown gave up waiting on the timer loop; it holds no durable state.
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _lifetime.CancelAsync().ConfigureAwait(false);
        _lifetime.Dispose();
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        var interval = TimeSpan.FromHours(Math.Max(1, _options.Backup.IntervalHours));
        try
        {
            using var timer = new PeriodicTimer(interval, _timeProvider);
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                _ = await _backups.CreateAsync("scheduled", cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Stopping the server ends the periodic loop.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogError(exception, "The periodic backup loop stopped unexpectedly.");
        }
    }
}
