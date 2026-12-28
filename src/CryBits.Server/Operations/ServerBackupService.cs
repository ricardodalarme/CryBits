using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.EntityFrameworkCore.Archive;
using CryBits.Server.Options;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CryBits.Server.Operations;

/// <summary>
/// Takes the server's backups: the periodic one, the one before a version or game change, and the one
/// before a database migration.
/// </summary>
/// <remarks>
/// Every backup runs off the tick thread. The service records the newest result in the
/// <see cref="BackupStatusTracker"/> so health and logs show the last backup, its size, and any problem.
/// </remarks>
public sealed class ServerBackupService
{
    private readonly ServerOptions _options;
    private readonly BackupStatusTracker? _status;
    private readonly ILogger<ServerBackupService> _logger;
    private readonly BackupService _backups;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the service.</summary>
    /// <param name="options">The server options.</param>
    /// <param name="status">The tracker health reads, or <see langword="null"/> when none is composed.</param>
    /// <param name="logger">The logger, or <see langword="null"/> for a null logger.</param>
    /// <param name="timeProvider">The clock, or <see langword="null"/> for the system clock.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public ServerBackupService(
        ServerOptions options,
        BackupStatusTracker? status = null,
        ILogger<ServerBackupService>? logger = null,
        TimeProvider? timeProvider = null
    )
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _status = status;
        _logger = logger ?? NullLogger<ServerBackupService>.Instance;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _backups = new BackupService(_timeProvider);
    }

    /// <summary>Builds the backup request implied by the server options.</summary>
    /// <returns>The request, or <see langword="null"/> when automatic backups are disabled.</returns>
    public BackupRequest? BuildRequest()
    {
        if (!_options.Backup.Enabled)
        {
            return null;
        }

        var folder = _options.Backup.ResolveFolder(_options);
        var gameFolder =
            string.IsNullOrWhiteSpace(_options.Game) || !Directory.Exists(_options.Game) ? null : _options.Game;
        return new BackupRequest
        {
            Database = _options.ResolveConnectionString(),
            Provider =
                _options.Persistence.Provider == ServerPersistenceProvider.Sqlite
                    ? PersistenceProvider.Sqlite
                    : PersistenceProvider.Postgres,
            GameFolder = gameFolder,
            OutputFolder = folder,
            Keep = Math.Max(1, _options.Backup.Keep),
            CopyTo = string.IsNullOrWhiteSpace(_options.Backup.CopyTo) ? null : _options.Backup.CopyTo,
            Password = string.IsNullOrEmpty(_options.Backup.Password) ? null : _options.Backup.Password,
        };
    }

    /// <summary>Takes a backup and records the outcome for health and logs.</summary>
    /// <param name="reason">Why the backup is being taken, for the log.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The backup result, or a stable failure.</returns>
    public async Task<Result<BackupResult>> CreateAsync(string reason, CancellationToken cancellationToken = default)
    {
        var request = BuildRequest();
        if (request is null)
        {
            return Result<BackupResult>.Fail(BackupErrors.InvalidRequestError("Automatic backups are disabled."));
        }

        Result<BackupResult> result;
        try
        {
            result = await _backups.CreateAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            result = Result<BackupResult>.Fail(
                BackupErrors.RestoreFailedError("The backup threw: " + exception.Message)
            );
        }

        if (result.IsSuccess)
        {
            _status?.RecordSuccess(result.Value);
            _logger.LogInformation(
                "Backup written ({Reason}): {Path}, {Bytes} bytes, {Summary}; kept {Kept}.",
                reason,
                result.Value.Path,
                result.Value.Bytes,
                result.Value.Verification.Summary,
                result.Value.Kept
            );
        }
        else
        {
            _status?.RecordFailure($"{result.Error.Code}: {result.Error.Message}");
            _logger.LogError(
                "Backup failed ({Reason}) with {ErrorCode}: {Message}",
                reason,
                result.Error.Code,
                result.Error.Message
            );
        }

        return result;
    }

    /// <summary>Takes a backup when the engine version or the game folder changed since the newest one.</summary>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The new backup, or <see langword="null"/> when no backup was needed.</returns>
    public async Task<Result<BackupResult?>> EnsureVersionBackupAsync(CancellationToken cancellationToken = default)
    {
        var request = BuildRequest();
        if (request is null)
        {
            return Result<BackupResult?>.Ok(null);
        }

        var hasData = await BackupService
            .HasDataAsync(request.Database, request.Provider, cancellationToken)
            .ConfigureAwait(false);
        if (hasData.IsFailure)
        {
            _status?.RecordFailure($"{hasData.Error.Code}: {hasData.Error.Message}");
            _logger.LogError("The pre-version backup could not check the database: {Message}", hasData.Error.Message);
            return Result<BackupResult?>.Fail(hasData.Error);
        }

        if (!hasData.Value)
        {
            return Result<BackupResult?>.Ok(null);
        }

        var exclusions = new List<string> { request.OutputFolder };
        if (request.CopyTo is not null)
        {
            exclusions.Add(request.CopyTo);
        }

        var databaseFile =
            request.Provider == PersistenceProvider.Sqlite
                ? new SqliteConnectionStringBuilder(request.Database).DataSource
                : null;
        var fingerprint = BackupService.FingerprintGameFolder(
            request.GameFolder ?? string.Empty,
            exclusions,
            string.IsNullOrWhiteSpace(databaseFile) ? null : databaseFile
        );
        var existing = BackupService.List(request.OutputFolder);
        if (existing.Length > 0)
        {
            var newest = existing[0];
            var manifest = await _backups
                .ReadManifestAsync(newest.Path, request.Password, cancellationToken)
                .ConfigureAwait(false);
            if (manifest.IsSuccess)
            {
                _status?.Seed(
                    new BackupResult(
                        newest.Path,
                        newest.Bytes,
                        manifest.Value.Files.Length > 0 && !string.IsNullOrEmpty(request.Password),
                        0,
                        0,
                        null,
                        new BackupVerification(
                            newest.Path,
                            newest.Bytes,
                            false,
                            manifest.Value,
                            0,
                            0,
                            false,
                            "existing backup"
                        )
                    )
                );

                if (
                    string.Equals(manifest.Value.EngineVersion, BackupService.EngineVersion, StringComparison.Ordinal)
                    && string.Equals(manifest.Value.GameFingerprint, fingerprint, StringComparison.Ordinal)
                )
                {
                    return Result<BackupResult?>.Ok(null);
                }
            }
        }

        var created = await CreateAsync("before a version or game change", cancellationToken).ConfigureAwait(false);
        return created.IsFailure ? Result<BackupResult?>.Fail(created.Error) : Result<BackupResult?>.Ok(created.Value);
    }

    /// <summary>Takes a backup before pending migrations change the database schema, reporting only the file path.</summary>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The new backup path, or <see langword="null"/> when there was nothing to back up.</returns>
    public async Task<Result<string?>> BeforeMigrationPathAsync(CancellationToken cancellationToken = default)
    {
        var result = await BeforeMigrationAsync(cancellationToken).ConfigureAwait(false);
        return result.IsFailure ? Result<string?>.Fail(result.Error) : Result<string?>.Ok(result.Value?.Path);
    }

    /// <summary>Takes a backup before pending migrations change the database schema.</summary>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The new backup, or <see langword="null"/> when there is no data or backups are disabled.</returns>
    public async Task<Result<BackupResult?>> BeforeMigrationAsync(CancellationToken cancellationToken = default)
    {
        var request = BuildRequest();
        if (request is null)
        {
            return Result<BackupResult?>.Ok(null);
        }

        var hasData = await BackupService
            .HasDataAsync(request.Database, request.Provider, cancellationToken)
            .ConfigureAwait(false);
        if (hasData.IsFailure)
        {
            return Result<BackupResult?>.Fail(hasData.Error);
        }

        if (!hasData.Value)
        {
            return Result<BackupResult?>.Ok(null);
        }

        var created = await CreateAsync("before database migration", cancellationToken).ConfigureAwait(false);
        return created.IsFailure ? Result<BackupResult?>.Fail(created.Error) : Result<BackupResult?>.Ok(created.Value);
    }
}
