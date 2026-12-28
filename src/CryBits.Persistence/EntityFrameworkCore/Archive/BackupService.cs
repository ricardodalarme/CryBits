using System.Collections.Immutable;
using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.Json;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore.Mapping;
using CryBits.Persistence.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CryBits.Persistence.EntityFrameworkCore.Archive;

/// <summary>
/// Takes, verifies and restores durable backups of a server database and its game folder.
/// </summary>
/// <remarks>
/// <para>
/// A backup is a single package: the manifest, a consistent copy of the database, and the compiled
/// game folder. SQLite is copied with <c>VACUUM INTO</c>, which takes a consistent snapshot of a live
/// database without blocking writers. PostgreSQL is dumped with <c>pg_dump</c>; the guide explains the
/// database's own tools for a large game.
/// </para>
/// <para>
/// Nothing here runs on the simulation tick thread. A backup verifies what it wrote by reading it back,
/// so a broken file is removed instead of being kept as if it were safe. A package may be encrypted with
/// a password using AES-256-GCM over a PBKDF2-derived key.
/// </para>
/// </remarks>
public sealed class BackupService
{
    private readonly TimeProvider _timeProvider;

    private const string ServerIsRunning = "The server is using this database. Stop it, then restore again.";

    /// <summary>Creates the service.</summary>
    /// <param name="timeProvider">The clock used for timestamps and names, or <see langword="null"/> for the system clock.</param>
    public BackupService(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>The engine version recorded in manifests and used to detect a version change.</summary>
    public static string EngineVersion =>
        typeof(BackupService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(BackupService).Assembly.GetName().Version?.ToString()
        ?? "unknown";

    /// <summary>Takes a backup, verifies it, copies it when asked, and applies the retention limit.</summary>
    /// <param name="request">What to back up and where to put it.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The created backup, or a stable failure after which no partial backup is left behind.</returns>
    public async Task<Result<BackupResult>> CreateAsync(
        BackupRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var validation = ValidateRequest(request);
        if (validation.IsFailure)
        {
            return Result<BackupResult>.Fail(validation.Error);
        }

        var outputFolder = Path.GetFullPath(request.OutputFolder);
        var copyTo = string.IsNullOrWhiteSpace(request.CopyTo) ? null : Path.GetFullPath(request.CopyTo);
        var gameFolder = string.IsNullOrWhiteSpace(request.GameFolder) ? null : Path.GetFullPath(request.GameFolder);
        if (gameFolder is not null && !Directory.Exists(gameFolder))
        {
            return Result<BackupResult>.Fail(
                BackupErrors.InvalidRequestError($"The game folder '{gameFolder}' does not exist.")
            );
        }

        var work = Directory.CreateTempSubdirectory("crybits-backup-").FullName;
        try
        {
            var databaseWork = Path.Combine(work, "database");
            Directory.CreateDirectory(databaseWork);
            var dump = await DumpDatabaseAsync(request.Provider, request.Database, work, cancellationToken)
                .ConfigureAwait(false);
            if (dump.IsFailure)
            {
                return Result<BackupResult>.Fail(dump.Error);
            }

            var exclusions = new List<string>();
            if (copyTo is not null)
            {
                exclusions.Add(copyTo);
            }

            exclusions.Add(outputFolder);
            var gameEntries = new List<BackupFileEntry>();
            if (gameFolder is not null)
            {
                var gameWork = Path.Combine(work, "game");
                Directory.CreateDirectory(gameWork);
                var gameFiles = CollectGameFiles(
                    gameFolder,
                    exclusions,
                    DatabaseFile(request.Database, request.Provider)
                );
                foreach (var (relative, full) in gameFiles)
                {
                    var destination = Path.Combine(gameWork, relative.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Copy(full, destination, overwrite: true);
                    var info = new FileInfo(destination);
                    gameEntries.Add(
                        new BackupFileEntry(
                            BackupFormat.GameFolder + relative,
                            BackupPackage.HashFile(destination),
                            info.Length
                        )
                    );
                }
            }

            var databaseEntry = BackupFormat.DatabaseFolder + Path.GetFileName(dump.Value.FilePath);
            var databaseInfo = new FileInfo(dump.Value.FilePath);
            var manifestFiles = new List<BackupFileEntry>
            {
                new(databaseEntry, BackupPackage.HashFile(dump.Value.FilePath), databaseInfo.Length),
            };
            manifestFiles.AddRange(gameEntries);

            var manifest = new BackupManifest(
                BackupManifest.CurrentFormatVersion,
                _timeProvider.GetUtcNow(),
                EngineVersion,
                request.Provider == PersistenceProvider.Sqlite ? "sqlite" : "postgres",
                dump.Value.Schema,
                databaseEntry,
                gameFolder is null ? string.Empty : Path.GetFileName(gameFolder),
                Fingerprint(gameEntries),
                [.. manifestFiles.OrderBy(file => file.Path, StringComparer.Ordinal)]
            );

            var zipPath = Path.Combine(work, "payload.zip");
            WriteZip(zipPath, manifest, work);
            var package = BackupPackage.Wrap(
                await File.ReadAllBytesAsync(zipPath, cancellationToken).ConfigureAwait(false),
                request.Password
            );

            Directory.CreateDirectory(outputFolder);
            var finalPath = UniqueBackupPath(outputFolder, manifest.CreatedAt);
            var temporaryPath = finalPath + ".partial";
            await File.WriteAllBytesAsync(temporaryPath, package, cancellationToken).ConfigureAwait(false);
            File.Move(temporaryPath, finalPath, overwrite: false);

            var verified = await VerifyAsync(finalPath, request.Password, cancellationToken).ConfigureAwait(false);
            if (verified.IsFailure)
            {
                TryDelete(finalPath);
                return Result<BackupResult>.Fail(verified.Error);
            }

            string? copiedPath = null;
            if (copyTo is not null)
            {
                Directory.CreateDirectory(copyTo);
                var copyPath = Path.Combine(copyTo, Path.GetFileName(finalPath));
                File.Copy(finalPath, copyPath, overwrite: true);
                if (
                    !string.Equals(
                        BackupPackage.HashFile(finalPath),
                        BackupPackage.HashFile(copyPath),
                        StringComparison.Ordinal
                    )
                )
                {
                    TryDelete(copyPath);
                    TryDelete(finalPath);
                    return Result<BackupResult>.Fail(
                        BackupErrors.RestoreFailedError($"The copy to '{copyTo}' does not match the backup.")
                    );
                }

                copiedPath = copyPath;
            }

            var (kept, removed) = ApplyRetention(outputFolder, request.Keep);
            return Result<BackupResult>.Ok(
                new BackupResult(
                    finalPath,
                    new FileInfo(finalPath).Length,
                    verified.Value.Encrypted,
                    kept,
                    removed,
                    copiedPath,
                    verified.Value
                )
            );
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<BackupResult>.Fail(
                BackupErrors.RestoreFailedError("The backup could not be written: " + exception.Message)
            );
        }
        finally
        {
            TryDeleteDirectory(work);
        }
    }

    /// <summary>Verifies that a backup package can be read and its contents match the manifest.</summary>
    /// <param name="backupPath">The backup file.</param>
    /// <param name="password">The password, or <see langword="null"/> when the package is not protected.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The verification summary, or the reason the backup is unusable.</returns>
#pragma warning disable CA1822 // Public API keeps its instance signature.
    public async Task<Result<BackupVerification>> VerifyAsync(
        string backupPath,
        string? password = null,
        CancellationToken cancellationToken = default
    )
    {
        if (string.IsNullOrWhiteSpace(backupPath) || !File.Exists(backupPath))
        {
            return Result<BackupVerification>.Fail(
                BackupErrors.NotFoundError($"The backup '{backupPath}' does not exist.")
            );
        }

        var loaded = await LoadAndVerifyAsync(backupPath, password, cancellationToken).ConfigureAwait(false);
        return loaded.IsFailure
            ? Result<BackupVerification>.Fail(loaded.Error)
            : Result<BackupVerification>.Ok(loaded.Value.Verification);
    }
#pragma warning restore CA1822

    /// <summary>Reads the manifest of a backup without checking every file checksum.</summary>
    /// <param name="backupPath">The backup file.</param>
    /// <param name="password">The password, or <see langword="null"/> when the package is not protected.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The manifest, or a stable failure.</returns>
#pragma warning disable CA1822 // Public API keeps its instance signature.
    public async Task<Result<BackupManifest>> ReadManifestAsync(
        string backupPath,
        string? password = null,
        CancellationToken cancellationToken = default
    )
    {
        if (string.IsNullOrWhiteSpace(backupPath) || !File.Exists(backupPath))
        {
            return Result<BackupManifest>.Fail(
                BackupErrors.NotFoundError($"The backup '{backupPath}' does not exist.")
            );
        }

        var bytes = await File.ReadAllBytesAsync(backupPath, cancellationToken).ConfigureAwait(false);
        var unwrapped = BackupPackage.Unwrap(bytes, password);
        if (unwrapped.IsFailure)
        {
            return Result<BackupManifest>.Fail(unwrapped.Error);
        }

        try
        {
            using var archive = new ZipArchive(new MemoryStream(unwrapped.Value.Zip), ZipArchiveMode.Read);
            return BackupPackage.ReadManifest(archive);
        }
        catch (InvalidDataException exception)
        {
            return Result<BackupManifest>.Fail(
                BackupErrors.InvalidFormatError("The backup archive is damaged: " + exception.Message)
            );
        }
    }
#pragma warning restore CA1822

    /// <summary>Reports whether a database has a CryBits schema with at least one account or character.</summary>
    /// <param name="connectionString">The database connection string.</param>
    /// <param name="provider">The database provider.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>True when there is data to back up; false for a missing or empty database.</returns>
    public static async Task<Result<bool>> HasDataAsync(
        string connectionString,
        PersistenceProvider provider,
        CancellationToken cancellationToken = default
    )
    {
        if (provider == PersistenceProvider.Sqlite)
        {
            var dataSource = SqliteDataSource(connectionString);
            if (dataSource.IsFailure)
            {
                return Result<bool>.Fail(dataSource.Error);
            }

            if (!File.Exists(dataSource.Value))
            {
                return Result<bool>.Ok(false);
            }
        }

        try
        {
            await using var context = CreateContext(connectionString, provider);
            if (provider == PersistenceProvider.Sqlite)
            {
                var tables = await ReadSqliteTablesAsync(context, cancellationToken).ConfigureAwait(false);
                if (
                    !tables.Contains("accounts", StringComparer.Ordinal)
                    || !tables.Contains("characters", StringComparer.Ordinal)
                )
                {
                    return Result<bool>.Ok(false);
                }
            }

            var anyAccount = await context.Accounts.AsNoTracking().AnyAsync(cancellationToken).ConfigureAwait(false);
            if (anyAccount)
            {
                return Result<bool>.Ok(true);
            }

            var anyCharacter = await context
                .Characters.AsNoTracking()
                .AnyAsync(cancellationToken)
                .ConfigureAwait(false);
            return Result<bool>.Ok(anyCharacter);
        }
        catch (Exception exception)
            when (exception is DbException or DbUpdateException or InvalidOperationException or ArgumentException)
        {
            return Result<bool>.Fail(
                BackupErrors.DatabaseFailedError("The database could not be checked for data: " + exception.Message)
            );
        }
    }

    /// <summary>Restores a backup into a new or empty folder, suitable for a test server.</summary>
    /// <param name="request">The backup and target folder.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>What was restored, or a stable failure.</returns>
#pragma warning disable CA1822 // Public API keeps its instance signature.
    public async Task<Result<RestoreToFolderResult>> RestoreToFolderAsync(
        RestoreToFolderRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.TargetFolder))
        {
            return Result<RestoreToFolderResult>.Fail(BackupErrors.InvalidRequestError("A target folder is required."));
        }

        var target = Path.GetFullPath(request.TargetFolder);
        if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any() && !request.Force)
        {
            return Result<RestoreToFolderResult>.Fail(
                BackupErrors.TargetExistsError($"The folder '{target}' is not empty; pass --force to overwrite it.")
            );
        }

        var loaded = await LoadAndVerifyAsync(request.BackupPath, request.Password, cancellationToken)
            .ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result<RestoreToFolderResult>.Fail(loaded.Error);
        }

        var staging = Directory.CreateTempSubdirectory("crybits-restore-").FullName;
        try
        {
            using var archive = new ZipArchive(new MemoryStream(loaded.Value.Zip), ZipArchiveMode.Read);
            var extracted = BackupPackage.ExtractTo(archive, staging);
            if (extracted.IsFailure)
            {
                return Result<RestoreToFolderResult>.Fail(extracted.Error);
            }

            Directory.CreateDirectory(target);
            var gameFiles = 0;
            foreach (var file in Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(staging, file).Replace('\\', '/');
                if (
                    relative.Equals(BackupFormat.ManifestEntry, StringComparison.Ordinal)
                    || IsDatabaseFile(relative, database: null)
                )
                {
                    continue;
                }

                var destination = Path.Combine(target, relative.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file, destination, overwrite: true);
                if (relative.StartsWith(BackupFormat.GameFolder, StringComparison.Ordinal))
                {
                    gameFiles++;
                }
            }

            var databasePath = Path.Combine(
                target,
                loaded.Value.Manifest.DatabaseEntry.Replace('/', Path.DirectorySeparatorChar)
            );
            return Result<RestoreToFolderResult>.Ok(
                new RestoreToFolderResult(
                    target,
                    File.Exists(databasePath) ? databasePath : null,
                    gameFiles,
                    loaded.Value.Verification.Accounts,
                    loaded.Value.Verification.Characters,
                    loaded.Value.Verification
                )
            );
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<RestoreToFolderResult>.Fail(
                BackupErrors.RestoreFailedError("The backup could not be restored: " + exception.Message)
            );
        }
        finally
        {
            TryDeleteDirectory(staging);
        }
    }
#pragma warning restore CA1822

    /// <summary>Describes or applies a restore over a live database.</summary>
    /// <param name="request">The backup, target, and whether the restore is confirmed.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The warning and, when confirmed, what was replaced.</returns>
    public async Task<Result<RestoreInPlaceResult>> RestoreInPlaceAsync(
        RestoreInPlaceRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.TargetDatabase))
        {
            return Result<RestoreInPlaceResult>.Fail(
                BackupErrors.InvalidRequestError("A target database connection string is required.")
            );
        }

        var loaded = await LoadAndVerifyAsync(request.BackupPath, request.Password, cancellationToken)
            .ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result<RestoreInPlaceResult>.Fail(loaded.Error);
        }

        if (
            loaded.Value.Manifest.Provider == "sqlite" && request.Provider != PersistenceProvider.Sqlite
            || loaded.Value.Manifest.Provider == "postgres" && request.Provider != PersistenceProvider.Postgres
        )
        {
            return Result<RestoreInPlaceResult>.Fail(
                BackupErrors.InvalidRequestError(
                    $"The backup is from the {loaded.Value.Manifest.Provider} provider, not {request.Provider}."
                )
            );
        }

        var warning = await DescribeLossAsync(loaded.Value, request.TargetDatabase, request.Provider, cancellationToken)
            .ConfigureAwait(false);
        if (!request.Force)
        {
            return Result<RestoreInPlaceResult>.Ok(
                new RestoreInPlaceResult(false, warning, null, null, 0, loaded.Value.Verification)
            );
        }

        using var held = ServerDatabaseLock.TryAcquire(request.TargetDatabase, request.Provider);
        if (held is null)
        {
            return Result<RestoreInPlaceResult>.Fail(BackupErrors.RestoreFailedError(ServerIsRunning));
        }

        var staging = Directory.CreateTempSubdirectory("crybits-restore-").FullName;
        try
        {
            using var archive = new ZipArchive(new MemoryStream(loaded.Value.Zip), ZipArchiveMode.Read);
            var extracted = BackupPackage.ExtractTo(archive, staging);
            if (extracted.IsFailure)
            {
                return Result<RestoreInPlaceResult>.Fail(extracted.Error);
            }

            string? safetyCopy = null;
            string? databaseTarget;
            if (request.Provider == PersistenceProvider.Sqlite)
            {
                var databasePath = SqliteDataSource(request.TargetDatabase);
                if (databasePath.IsFailure)
                {
                    return Result<RestoreInPlaceResult>.Fail(databasePath.Error);
                }

                var targetPath = Path.GetFullPath(databasePath.Value);
                Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
                if (File.Exists(targetPath))
                {
                    safetyCopy =
                        targetPath
                        + ".before-restore-"
                        + _timeProvider.GetUtcNow().UtcTicks.ToString(CultureInfo.InvariantCulture);
                    await CopyBeforeRestoreAsync(targetPath, safetyCopy, cancellationToken).ConfigureAwait(false);
                }

                var sourcePath = Path.Combine(
                    staging,
                    loaded.Value.Manifest.DatabaseEntry.Replace('/', Path.DirectorySeparatorChar)
                );
                if (!File.Exists(sourcePath))
                {
                    return Result<RestoreInPlaceResult>.Fail(
                        BackupErrors.CorruptError("The backup database file is missing.")
                    );
                }

                // Pooled connections keep the file and its log open, and would write them over the restore.
                SqliteConnection.ClearAllPools();
                File.Copy(sourcePath, targetPath, overwrite: true);
                TryDelete(targetPath + "-wal");
                TryDelete(targetPath + "-shm");

                var targetConnection = new SqliteConnectionStringBuilder
                {
                    DataSource = targetPath,
                    Pooling = false,
                }.ToString();
                var opened = await ReadLiveDatabaseAsync(
                        targetConnection,
                        PersistenceProvider.Sqlite,
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                if (opened.IsFailure)
                {
                    return Result<RestoreInPlaceResult>.Fail(opened.Error);
                }

                databaseTarget = targetPath;
            }
            else
            {
                var dumpPath = Path.Combine(
                    staging,
                    loaded.Value.Manifest.DatabaseEntry.Replace('/', Path.DirectorySeparatorChar)
                );
                var restored = await RestorePostgresDumpAsync(request.TargetDatabase, dumpPath, cancellationToken)
                    .ConfigureAwait(false);
                if (restored.IsFailure)
                {
                    return Result<RestoreInPlaceResult>.Fail(restored.Error);
                }

                databaseTarget = "postgres";
            }

            var gameFiles = 0;
            if (!string.IsNullOrWhiteSpace(request.TargetGameFolder))
            {
                var gameTarget = Path.GetFullPath(request.TargetGameFolder);
                Directory.CreateDirectory(gameTarget);
                var gameStaging = Path.Combine(staging, "game");
                var restoredDatabase = DatabaseFile(request.TargetDatabase, request.Provider);
                if (Directory.Exists(gameStaging))
                {
                    foreach (var file in Directory.EnumerateFiles(gameStaging, "*", SearchOption.AllDirectories))
                    {
                        var relative = Path.GetRelativePath(gameStaging, file);
                        var destination = Path.Combine(gameTarget, relative);

                        // A backup may hold a raw copy of the database; it must not replace the restored one.
                        if (IsDatabaseFile(destination, restoredDatabase))
                        {
                            continue;
                        }

                        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                        File.Copy(file, destination, overwrite: true);
                        gameFiles++;
                    }
                }
            }

            return Result<RestoreInPlaceResult>.Ok(
                new RestoreInPlaceResult(
                    true,
                    warning,
                    databaseTarget,
                    safetyCopy,
                    gameFiles,
                    loaded.Value.Verification
                )
            );
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<RestoreInPlaceResult>.Fail(
                BackupErrors.RestoreFailedError("The backup could not be restored: " + exception.Message)
            );
        }
        finally
        {
            TryDeleteDirectory(staging);
        }
    }

    /// <summary>Compares one character in a backup with the target database and optionally restores it.</summary>
    /// <param name="request">The backup, character, target database, and whether to apply.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The comparison, warning, and whether the row was replaced.</returns>
#pragma warning disable CA1822 // Public API keeps its instance signature.
    public async Task<Result<CharacterRestoreResult>> RestoreCharacterAsync(
        CharacterRestoreRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.Character))
        {
            return Result<CharacterRestoreResult>.Fail(
                BackupErrors.InvalidRequestError("A character name or identity is required.")
            );
        }

        using var held = request.Apply ? ServerDatabaseLock.TryAcquire(request.TargetDatabase, request.Provider) : null;
        if (request.Apply && held is null)
        {
            return Result<CharacterRestoreResult>.Fail(BackupErrors.RestoreFailedError(ServerIsRunning));
        }

        var loaded = await LoadAndVerifyAsync(request.BackupPath, request.Password, cancellationToken)
            .ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result<CharacterRestoreResult>.Fail(loaded.Error);
        }

        if (loaded.Value.Manifest.Provider != "sqlite")
        {
            return Result<CharacterRestoreResult>.Fail(
                BackupErrors.UnsupportedError(
                    "Single-character restore is available for SQLite backups. For PostgreSQL, restore the dump to a test database or use the database's own tools."
                )
            );
        }

        if (request.Provider != PersistenceProvider.Sqlite)
        {
            return Result<CharacterRestoreResult>.Fail(
                BackupErrors.UnsupportedError("Single-character restore targets a SQLite database.")
            );
        }

        var staging = Directory.CreateTempSubdirectory("crybits-character-").FullName;
        try
        {
            string backupDatabase;
            using (var archive = new ZipArchive(new MemoryStream(loaded.Value.Zip), ZipArchiveMode.Read))
            {
                var extracted = BackupPackage.ExtractTo(archive, staging);
                if (extracted.IsFailure)
                {
                    return Result<CharacterRestoreResult>.Fail(extracted.Error);
                }

                backupDatabase = Path.Combine(
                    staging,
                    loaded.Value.Manifest.DatabaseEntry.Replace('/', Path.DirectorySeparatorChar)
                );
            }

            if (!File.Exists(backupDatabase))
            {
                return Result<CharacterRestoreResult>.Fail(
                    BackupErrors.CorruptError("The backup database file is missing.")
                );
            }

            var backupRecord = await FindCharacterAsync(backupDatabase, request.Character, cancellationToken)
                .ConfigureAwait(false);
            if (backupRecord.IsFailure)
            {
                return Result<CharacterRestoreResult>.Fail(backupRecord.Error);
            }

            var currentRecord = await FindCharacterByOutcomeAsync(
                    request.TargetDatabase,
                    backupRecord.Value.Id,
                    cancellationToken
                )
                .ConfigureAwait(false);
            if (currentRecord.IsFailure)
            {
                return Result<CharacterRestoreResult>.Fail(currentRecord.Error);
            }

            var backup = ToSummary(backupRecord.Value);
            var current = currentRecord.Value is null ? null : ToSummary(currentRecord.Value);
            var changes = DescribeChanges(current, backup);
            var warning = current is null
                ? $"The character {backup.Name} is not in the target database; restoring creates it from the backup taken at {loaded.Value.Manifest.CreatedAt:u}."
                : $"Restoring replaces {backup.Name} with the copy from {loaded.Value.Manifest.CreatedAt:u}; changes since then are lost: {(changes.Length == 0 ? "none" : string.Join("; ", changes))}.";

            // A stack that lay on the ground is still listed in the backup row and is given back on the next
            // login, whether or not somebody else has picked it up since.
            var onGround = backupRecord
                .Value.State.Owed.Select(owed =>
                    $"{owed.Amount.ToString(CultureInfo.InvariantCulture)} x {owed.Item.Value:D}"
                )
                .ToArray();
            if (onGround.Length > 0)
            {
                warning +=
                    $" WARNING: the backup also holds dropped stacks that were on the ground ({string.Join("; ", onGround)}); "
                    + "they return to the character on the next login, so anyone who picked them up since keeps a copy.";
            }

            if (!request.Apply)
            {
                return Result<CharacterRestoreResult>.Ok(
                    new CharacterRestoreResult(
                        backup.CharacterId,
                        backup,
                        current,
                        changes,
                        warning,
                        false,
                        null,
                        loaded.Value.Verification
                    )
                );
            }

            await using var target = EfPersistenceStore.Create(PersistenceProvider.Sqlite, request.TargetDatabase);
            var account = await target
                .Accounts.GetAsync(backupRecord.Value.AccountId, cancellationToken)
                .ConfigureAwait(false);
            if (account.IsFailure)
            {
                return Result<CharacterRestoreResult>.Fail(
                    BackupErrors.RestoreFailedError(
                        $"The account {backupRecord.Value.AccountId} owning the character does not exist in the target database."
                    )
                );
            }

            Result<CharacterRecord> stored;
            if (currentRecord.Value is { } existing)
            {
                var replacement = backupRecord.Value with { Version = existing.Version };
                stored = await target
                    .Characters.UpdateAsync(replacement, existing.Version, cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                stored = await target
                    .Characters.CreateAsync(backupRecord.Value with { Version = 0 }, cancellationToken)
                    .ConfigureAwait(false);
            }

            return stored.IsFailure
                ? Result<CharacterRestoreResult>.Fail(
                    BackupErrors.RestoreFailedError("The character could not be restored: " + stored.Error.Message)
                )
                : Result<CharacterRestoreResult>.Ok(
                    new CharacterRestoreResult(
                        backup.CharacterId,
                        backup,
                        current,
                        changes,
                        warning,
                        true,
                        stored.Value.Version,
                        loaded.Value.Verification
                    )
                );
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<CharacterRestoreResult>.Fail(
                BackupErrors.RestoreFailedError("The character could not be restored: " + exception.Message)
            );
        }
        finally
        {
            TryDeleteDirectory(staging);
        }
    }
#pragma warning restore CA1822

    /// <summary>Lists the backup files in a folder, newest first.</summary>
    /// <param name="folder">The folder to scan.</param>
    /// <returns>The backup files, or an empty list when the folder does not exist.</returns>
    public static ImmutableArray<BackupFileInfo> List(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            return [];
        }

        return
        [
            .. Directory
                .EnumerateFiles(folder, "*" + BackupFormat.Extension)
                .Select(path => new BackupFileInfo(
                    path,
                    new FileInfo(path).Length,
                    new FileInfo(path).LastWriteTimeUtc
                ))
                .OrderByDescending(file => Path.GetFileName(file.Path), StringComparer.Ordinal),
        ];
    }

    /// <summary>Computes the fingerprint of a game folder from its relative file list and content hashes.</summary>
    /// <param name="folder">The game folder.</param>
    /// <param name="excludedFolders">Folders inside it to ignore, such as a backup destination.</param>
    /// <param name="databaseFile">The SQLite database file to ignore when it lies inside the folder.</param>
    /// <returns>The lowercase hex fingerprint, or an empty string when the folder is absent or empty.</returns>
    public static string FingerprintGameFolder(
        string folder,
        IReadOnlyCollection<string>? excludedFolders = null,
        string? databaseFile = null
    )
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            return string.Empty;
        }

        var excluded = (excludedFolders ?? []).Select(Path.GetFullPath).ToArray();
        var gameFiles = CollectGameFiles(
            Path.GetFullPath(folder),
            excluded,
            databaseFile is null ? null : Path.GetFullPath(databaseFile)
        );
        if (gameFiles.Length == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        foreach (var (relative, full) in gameFiles)
        {
            builder.Append(relative).Append(':').Append(BackupPackage.HashFile(full)).Append('\n');
        }

        return BackupPackage.HashText(builder.ToString());
    }

    private static Result ValidateRequest(BackupRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Database))
        {
            return Result.Fail(BackupErrors.InvalidRequestError("A database connection string is required."));
        }

        if (string.IsNullOrWhiteSpace(request.OutputFolder))
        {
            return Result.Fail(BackupErrors.InvalidRequestError("An output folder is required."));
        }

        if (request.Keep < 1)
        {
            return Result.Fail(BackupErrors.InvalidRequestError("Keep must be at least one backup."));
        }

        return Result.Ok();
    }

    private static async Task<Result<(string FilePath, string Schema)>> DumpDatabaseAsync(
        PersistenceProvider provider,
        string connectionString,
        string work,
        CancellationToken cancellationToken
    )
    {
        var folder = Path.Combine(work, "database");
        Directory.CreateDirectory(folder);
        return provider == PersistenceProvider.Sqlite
            ? await DumpSqliteAsync(connectionString, folder, cancellationToken).ConfigureAwait(false)
            : await DumpPostgresAsync(connectionString, folder, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Copies the database a restore is about to replace, including what only its log holds.</summary>
    private static async Task CopyBeforeRestoreAsync(string database, string copy, CancellationToken cancellationToken)
    {
        try
        {
            var connection = new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString();
            await using var context = new SqliteCryBitsDbContext(connection);
            await VacuumIntoAsync(context, copy, cancellationToken).ConfigureAwait(false);
        }
        catch (DbException)
        {
            // A damaged database cannot be read through SQLite, and is a reason to restore. Keep its bytes.
            File.Copy(database, copy, overwrite: true);
            if (File.Exists(database + "-wal"))
            {
                File.Copy(database + "-wal", copy + "-wal", overwrite: true);
            }
        }
    }

    private static Task<int> VacuumIntoAsync(DbContext context, string destination, CancellationToken cancellationToken)
    {
        // VACUUM INTO takes no parameter here; the path is quoted as a SQL literal.
        var statement = "VACUUM INTO '" + destination.Replace("'", "''", StringComparison.Ordinal) + "'";
        return context.Database.ExecuteSqlRawAsync(statement, cancellationToken);
    }

    private static async Task<Result<(string FilePath, string Schema)>> DumpSqliteAsync(
        string connectionString,
        string folder,
        CancellationToken cancellationToken
    )
    {
        var dataSource = SqliteDataSource(connectionString);
        if (dataSource.IsFailure)
        {
            return Result<(string, string)>.Fail(dataSource.Error);
        }

        if (!File.Exists(dataSource.Value))
        {
            return Result<(string, string)>.Fail(
                BackupErrors.DatabaseFailedError($"The SQLite database '{dataSource.Value}' does not exist.")
            );
        }

        var destination = Path.Combine(folder, "crybits.db");
        try
        {
            await using var context = new SqliteCryBitsDbContext(connectionString);
            var tables = await ReadSqliteTablesAsync(context, cancellationToken).ConfigureAwait(false);
            if (
                !tables.Contains("characters", StringComparer.Ordinal)
                || !tables.Contains("accounts", StringComparer.Ordinal)
            )
            {
                return Result<(string, string)>.Fail(
                    BackupErrors.DatabaseFailedError("The SQLite database has no CryBits schema to back up.")
                );
            }

            var schema = await ReadSqliteSchemaAsync(context, cancellationToken).ConfigureAwait(false);
            await VacuumIntoAsync(context, destination, cancellationToken).ConfigureAwait(false);
            return Result<(string, string)>.Ok((destination, schema));
        }
        catch (Exception exception)
            when (exception is DbException or DbUpdateException or TimeoutException or InvalidOperationException)
        {
            return Result<(string, string)>.Fail(
                BackupErrors.DatabaseFailedError("The SQLite database could not be backed up: " + exception.Message)
            );
        }
    }

    private static async Task<Result<(string FilePath, string Schema)>> DumpPostgresAsync(
        string connectionString,
        string folder,
        CancellationToken cancellationToken
    )
    {
        var schema = await ReadPostgresSchemaAsync(connectionString, cancellationToken).ConfigureAwait(false);
        var destination = Path.Combine(folder, "crybits.sql");
        NpgsqlConnectionStringBuilder builder;
        try
        {
            builder = [with(connectionString)];
        }
        catch (ArgumentException exception)
        {
            return Result<(string, string)>.Fail(
                BackupErrors.InvalidRequestError("The PostgreSQL connection string is invalid: " + exception.Message)
            );
        }

        var start = new ProcessStartInfo("pg_dump")
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        foreach (
            var argument in new[]
            {
                "--format=plain",
                "--clean",
                "--if-exists",
                "--no-owner",
                "--no-privileges",
                "--file",
                destination,
            }
        )
        {
            start.ArgumentList.Add(argument);
        }

        if (!string.IsNullOrWhiteSpace(builder.Host))
        {
            start.ArgumentList.Add("--host");
            start.ArgumentList.Add(builder.Host);
        }

        if (builder.Port > 0)
        {
            start.ArgumentList.Add("--port");
            start.ArgumentList.Add(builder.Port.ToString(CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(builder.Username))
        {
            start.ArgumentList.Add("--username");
            start.ArgumentList.Add(builder.Username);
        }

        if (!string.IsNullOrWhiteSpace(builder.Database))
        {
            start.ArgumentList.Add("--dbname");
            start.ArgumentList.Add(builder.Database);
        }

        if (!string.IsNullOrEmpty(builder.Password))
        {
            start.Environment["PGPASSWORD"] = builder.Password;
        }

        try
        {
            using var process = Process.Start(start);
            if (process is null)
            {
                return Result<(string, string)>.Fail(BackupErrors.DatabaseFailedError("pg_dump could not be started."));
            }

            var error = await process.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            if (process.ExitCode != 0)
            {
                return Result<(string, string)>.Fail(
                    BackupErrors.DatabaseFailedError("pg_dump failed: " + error.Trim())
                );
            }

            return Result<(string, string)>.Ok((destination, schema));
        }
        catch (Exception exception)
            when (exception is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return Result<(string, string)>.Fail(
                BackupErrors.DatabaseFailedError(
                    "pg_dump is not available or could not run; install the PostgreSQL client tools or use the database's own tools: "
                        + exception.Message
                )
            );
        }
    }

    private static async Task<Result> RestorePostgresDumpAsync(
        string connectionString,
        string dumpPath,
        CancellationToken cancellationToken
    )
    {
        if (!File.Exists(dumpPath))
        {
            return Result.Fail(BackupErrors.CorruptError("The backup database dump is missing."));
        }

        NpgsqlConnectionStringBuilder builder;
        try
        {
            builder = [with(connectionString)];
        }
        catch (ArgumentException exception)
        {
            return Result.Fail(
                BackupErrors.InvalidRequestError("The PostgreSQL connection string is invalid: " + exception.Message)
            );
        }

        var start = new ProcessStartInfo("psql")
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        foreach (var argument in new[] { "--set", "ON_ERROR_STOP=1", "--single-transaction", "--file", dumpPath })
        {
            start.ArgumentList.Add(argument);
        }

        if (!string.IsNullOrWhiteSpace(builder.Host))
        {
            start.ArgumentList.Add("--host");
            start.ArgumentList.Add(builder.Host);
        }

        if (builder.Port > 0)
        {
            start.ArgumentList.Add("--port");
            start.ArgumentList.Add(builder.Port.ToString(CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(builder.Username))
        {
            start.ArgumentList.Add("--username");
            start.ArgumentList.Add(builder.Username);
        }

        if (!string.IsNullOrWhiteSpace(builder.Database))
        {
            start.ArgumentList.Add("--dbname");
            start.ArgumentList.Add(builder.Database);
        }

        if (!string.IsNullOrEmpty(builder.Password))
        {
            start.Environment["PGPASSWORD"] = builder.Password;
        }

        try
        {
            using var process = Process.Start(start);
            if (process is null)
            {
                return Result.Fail(BackupErrors.RestoreFailedError("psql could not be started."));
            }

            var error = await process.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return process.ExitCode == 0
                ? Result.Ok()
                : Result.Fail(BackupErrors.RestoreFailedError("psql failed: " + error.Trim()));
        }
        catch (Exception exception)
            when (exception is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return Result.Fail(
                BackupErrors.RestoreFailedError(
                    "psql is not available or could not run; restore the dump with the PostgreSQL tools: "
                        + exception.Message
                )
            );
        }
    }

    private static async Task<Result> CheckSchemaCoreAsync(string connectionString, CancellationToken cancellationToken)
    {
        try
        {
            await using var context = new SqliteCryBitsDbContext(connectionString);
            var tables = await ReadSqliteTablesAsync(context, cancellationToken).ConfigureAwait(false);
            return tables.Contains("characters", StringComparer.Ordinal)
                ? Result.Ok()
                : Result.Fail(BackupErrors.DatabaseFailedError("The database has no CryBits schema."));
        }
        catch (Exception exception) when (exception is DbException or DbUpdateException or InvalidOperationException)
        {
            return Result.Fail(
                BackupErrors.DatabaseFailedError("The database could not be read: " + exception.Message)
            );
        }
    }

    private static async Task<string> ReadSqliteSchemaAsync(
        CryBitsDbContext context,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var applied = await context.Database.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false);
            return applied.LastOrDefault() ?? "none";
        }
        catch (Exception exception) when (exception is DbException or DbUpdateException or InvalidOperationException)
        {
            return "unknown";
        }
    }

    private static async Task<string> ReadPostgresSchemaAsync(
        string connectionString,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await using var context = new PostgresCryBitsDbContext(connectionString);
            var applied = await context.Database.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false);
            return applied.LastOrDefault() ?? "none";
        }
        catch (Exception exception)
            when (exception is DbException or DbUpdateException or InvalidOperationException or ArgumentException)
        {
            return "unknown";
        }
    }

    private static async Task<Result<LoadedBackup>> LoadAndVerifyAsync(
        string backupPath,
        string? password,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(backupPath) || !File.Exists(backupPath))
        {
            return Result<LoadedBackup>.Fail(BackupErrors.NotFoundError($"The backup '{backupPath}' does not exist."));
        }

        var bytes = await File.ReadAllBytesAsync(backupPath, cancellationToken).ConfigureAwait(false);
        var unwrapped = BackupPackage.Unwrap(bytes, password);
        if (unwrapped.IsFailure)
        {
            return Result<LoadedBackup>.Fail(unwrapped.Error);
        }

        var (zip, encrypted) = unwrapped.Value;
        try
        {
            using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
            var manifestResult = BackupPackage.ReadManifest(archive);
            if (manifestResult.IsFailure)
            {
                return Result<LoadedBackup>.Fail(manifestResult.Error);
            }

            var manifest = manifestResult.Value;
            var listed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var file in manifest.Files)
            {
                if (!BackupPackage.IsSafeEntryPath(file.Path))
                {
                    return Result<LoadedBackup>.Fail(
                        BackupErrors.CorruptError($"The manifest names an unsafe entry '{file.Path}'.")
                    );
                }

                var entry = archive.GetEntry(file.Path);
                if (entry is null)
                {
                    return Result<LoadedBackup>.Fail(
                        BackupErrors.CorruptError($"The backup is missing the file '{file.Path}'.")
                    );
                }

                using var stream = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
                var hash = BackupPackage.HashStream(stream);
                if (entry.Length != file.Bytes || !string.Equals(hash, file.Sha256, StringComparison.Ordinal))
                {
                    return Result<LoadedBackup>.Fail(
                        BackupErrors.CorruptError(
                            $"The backup file '{file.Path}' does not match its manifest checksum."
                        )
                    );
                }

                listed.Add(file.Path);
            }

            foreach (var entry in archive.Entries)
            {
                if (!BackupPackage.IsSafeEntryPath(entry.FullName))
                {
                    return Result<LoadedBackup>.Fail(
                        BackupErrors.CorruptError($"The backup contains an unsafe entry '{entry.FullName}'.")
                    );
                }

                if (
                    !string.Equals(entry.FullName, BackupFormat.ManifestEntry, StringComparison.Ordinal)
                    && !listed.Contains(entry.FullName)
                )
                {
                    return Result<LoadedBackup>.Fail(
                        BackupErrors.CorruptError($"The backup contains an unlisted file '{entry.FullName}'.")
                    );
                }
            }

            if (!listed.Contains(manifest.DatabaseEntry))
            {
                return Result<LoadedBackup>.Fail(
                    BackupErrors.CorruptError("The backup manifest does not list its database file.")
                );
            }

            var verification = await VerifyDatabaseAsync(
                    archive,
                    manifest,
                    backupPath,
                    bytes.Length,
                    encrypted,
                    cancellationToken
                )
                .ConfigureAwait(false);
            if (verification.IsFailure)
            {
                return Result<LoadedBackup>.Fail(verification.Error);
            }

            return Result<LoadedBackup>.Ok(new LoadedBackup(zip, manifest, verification.Value));
        }
        catch (InvalidDataException exception)
        {
            return Result<LoadedBackup>.Fail(
                BackupErrors.InvalidFormatError("The backup archive is damaged: " + exception.Message)
            );
        }
    }

    private static async Task<Result<BackupVerification>> VerifyDatabaseAsync(
        ZipArchive archive,
        BackupManifest manifest,
        string backupPath,
        long bytes,
        bool encrypted,
        CancellationToken cancellationToken
    )
    {
        if (manifest.Provider == "postgres")
        {
            return Result<BackupVerification>.Ok(
                new BackupVerification(
                    backupPath,
                    bytes,
                    encrypted,
                    manifest,
                    0,
                    0,
                    false,
                    $"postgres: {manifest.Files.Length} file(s) verified; schema {manifest.DatabaseSchema}; restore with the PostgreSQL tools or a target database"
                )
            );
        }

        if (manifest.Provider != "sqlite")
        {
            return Result<BackupVerification>.Fail(
                BackupErrors.InvalidFormatError($"The backup names an unknown provider '{manifest.Provider}'.")
            );
        }

        var temp = Directory.CreateTempSubdirectory("crybits-verify-").FullName;
        try
        {
            var entry = archive.GetEntry(manifest.DatabaseEntry);
            if (entry is null)
            {
                return Result<BackupVerification>.Fail(
                    BackupErrors.CorruptError("The backup database file is missing.")
                );
            }

            var databasePath = Path.Combine(temp, "crybits.db");
            using (var input = await entry.OpenAsync(cancellationToken).ConfigureAwait(false))
            using (var output = File.Create(databasePath))
            {
                await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
            }

            var connectionString = $"Data Source={databasePath};Pooling=False";
            await using var context = new SqliteCryBitsDbContext(connectionString);
            var tables = await ReadSqliteTablesAsync(context, cancellationToken).ConfigureAwait(false);
            if (
                !tables.Contains("accounts", StringComparer.Ordinal)
                || !tables.Contains("characters", StringComparer.Ordinal)
            )
            {
                return Result<BackupVerification>.Fail(
                    BackupErrors.CorruptError("The backed-up SQLite database has no CryBits tables.")
                );
            }

            var characters = await ReadCharactersAsync(context, cancellationToken).ConfigureAwait(false);
            if (characters.IsFailure)
            {
                return Result<BackupVerification>.Fail(characters.Error);
            }

            var accounts = await context.Accounts.AsNoTracking().CountAsync(cancellationToken).ConfigureAwait(false);
            return Result<BackupVerification>.Ok(
                new BackupVerification(
                    backupPath,
                    bytes,
                    encrypted,
                    manifest,
                    accounts,
                    characters.Value.Length,
                    true,
                    $"sqlite: {manifest.Files.Length} file(s), accounts={accounts}, characters={characters.Value.Length}, schema {manifest.DatabaseSchema}"
                )
            );
        }
        catch (Exception exception)
            when (exception is DbException or DbUpdateException or InvalidDataException or IOException)
        {
            return Result<BackupVerification>.Fail(
                BackupErrors.CorruptError("The backed-up database cannot be read: " + exception.Message)
            );
        }
        finally
        {
            TryDeleteDirectory(temp);
        }
    }

    private static async Task<Result<ImmutableArray<CharacterRecord>>> ReadCharactersAsync(
        CryBitsDbContext context,
        CancellationToken cancellationToken
    )
    {
        var entities = await context
            .Characters.AsNoTracking()
            .OrderBy(character => character.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var records = ImmutableArray.CreateBuilder<CharacterRecord>(entities.Count);
        foreach (var entity in entities)
        {
            var mapped = RecordMapping.ToRecord(entity);
            if (mapped.IsFailure)
            {
                return Result<ImmutableArray<CharacterRecord>>.Fail(
                    BackupErrors.CorruptError(
                        $"The character {entity.Id} in the database cannot be read: {mapped.Error.Message}"
                    )
                );
            }

            records.Add(mapped.Value);
        }

        return Result<ImmutableArray<CharacterRecord>>.Ok(records.ToImmutable());
    }

    private static async Task<ImmutableArray<string>> ReadSqliteTablesAsync(
        CryBitsDbContext context,
        CancellationToken cancellationToken
    )
    {
        var names = await context
            .Database.SqlQueryRaw<string>("SELECT name AS Value FROM sqlite_master WHERE type = 'table'")
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. names];
    }

    private static async Task<Result<LiveDatabase>> ReadLiveDatabaseAsync(
        string connectionString,
        PersistenceProvider provider,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await using var context = CreateContext(connectionString, provider);
            var characters = await ReadCharactersAsync(context, cancellationToken).ConfigureAwait(false);
            if (characters.IsFailure)
            {
                return Result<LiveDatabase>.Fail(characters.Error);
            }

            var accounts = await context.Accounts.AsNoTracking().CountAsync(cancellationToken).ConfigureAwait(false);
            var latest =
                characters.Value.Length == 0
                    ? (DateTimeOffset?)null
                    : characters.Value.Max(character => character.UpdatedAt);
            return Result<LiveDatabase>.Ok(new LiveDatabase(accounts, characters.Value, latest));
        }
        catch (Exception exception)
            when (exception is DbException or DbUpdateException or InvalidOperationException or ArgumentException)
        {
            return Result<LiveDatabase>.Fail(
                BackupErrors.DatabaseFailedError("The target database could not be read: " + exception.Message)
            );
        }
    }

    private static async Task<string> DescribeLossAsync(
        LoadedBackup backup,
        string targetConnection,
        PersistenceProvider provider,
        CancellationToken cancellationToken
    )
    {
        var manifest = backup.Manifest;
        if (manifest.Provider == "postgres")
        {
            return $"Restoring the PostgreSQL backup from {manifest.CreatedAt:u} replaces the schema and data of the target database; every change since then is lost.";
        }

        var result = await ReadLiveDatabaseAsync(targetConnection, provider, cancellationToken).ConfigureAwait(false);
        if (result.IsFailure)
        {
            return $"Restoring the backup from {manifest.CreatedAt:u} replaces the target database; every change since then is lost.";
        }

        var live = result.Value;
        var backupDatabase = await ReadBackupDatabaseAsync(backup, cancellationToken).ConfigureAwait(false);
        if (backupDatabase.IsFailure)
        {
            return $"Restoring the backup from {manifest.CreatedAt:u} replaces the target database; every change since then is lost.";
        }

        var backupCharacters = backupDatabase.Value.Characters.ToDictionary(character => character.Id);
        var changed = new List<string>();
        foreach (var current in live.Characters)
        {
            if (!backupCharacters.TryGetValue(current.Id, out var older))
            {
                changed.Add($"{current.NameDisplay} (created after the backup, will be removed)");
            }
            else if (!current.State.ContentEquals(older.State) || current.UpdatedAt != older.UpdatedAt)
            {
                changed.Add($"{current.NameDisplay} (changed since the backup)");
            }
        }

        var removed = backupDatabase.Value.Characters.Count(older =>
            live.Characters.All(current => current.Id != older.Id)
        );
        if (removed > 0)
        {
            changed.Add(
                $"{removed.ToString(CultureInfo.InvariantCulture)} character(s) deleted since the backup will return"
            );
        }

        var latest = live.LatestUpdate is { } at ? at.ToString("u", CultureInfo.InvariantCulture) : "unknown";
        var changes = changed.Count == 0 ? "none" : string.Join("; ", changed);
        return $"Restoring the backup from {manifest.CreatedAt:u} replaces the current database (latest write {latest}). Changes since then are lost: {changes}. Accounts: {live.Accounts.ToString(CultureInfo.InvariantCulture)} -> {backupDatabase.Value.Accounts.ToString(CultureInfo.InvariantCulture)}; characters: {live.Characters.Length.ToString(CultureInfo.InvariantCulture)} -> {backupDatabase.Value.Characters.Length.ToString(CultureInfo.InvariantCulture)}.";
    }

    private static async Task<Result<BackupDatabase>> ReadBackupDatabaseAsync(
        LoadedBackup backup,
        CancellationToken cancellationToken
    )
    {
        var temp = Directory.CreateTempSubdirectory("crybits-compare-").FullName;
        try
        {
            using var archive = new ZipArchive(new MemoryStream(backup.Zip), ZipArchiveMode.Read);
            var entry = archive.GetEntry(backup.Manifest.DatabaseEntry);
            if (entry is null)
            {
                return Result<BackupDatabase>.Fail(BackupErrors.CorruptError("The backup database file is missing."));
            }

            var databasePath = Path.Combine(temp, "crybits.db");
            using (var input = await entry.OpenAsync(cancellationToken).ConfigureAwait(false))
            using (var output = File.Create(databasePath))
            {
                await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
            }

            var live = await ReadLiveDatabaseAsync(
                    $"Data Source={databasePath};Pooling=False",
                    PersistenceProvider.Sqlite,
                    cancellationToken
                )
                .ConfigureAwait(false);
            return live.IsFailure
                ? Result<BackupDatabase>.Fail(live.Error)
                : Result<BackupDatabase>.Ok(new BackupDatabase(live.Value.Accounts, live.Value.Characters));
        }
        finally
        {
            TryDeleteDirectory(temp);
        }
    }

    private static async Task<Result<CharacterRecord>> FindCharacterAsync(
        string databasePath,
        string nameOrId,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await using var context = new SqliteCryBitsDbContext($"Data Source={databasePath};Pooling=False");
            var query = context.Characters.AsNoTracking();
            Entities.CharacterEntity? entity;
            if (Guid.TryParse(nameOrId, out var id))
            {
                entity = await query
                    .SingleOrDefaultAsync(character => character.Id == id, cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                var normalized = NormalizeName(nameOrId);
                entity = await query
                    .SingleOrDefaultAsync(character => character.NameNormalized == normalized, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (entity is null)
            {
                return Result<CharacterRecord>.Fail(
                    BackupErrors.CharacterNotFoundError($"The character '{nameOrId}' is not in the backup.")
                );
            }

            var mapped = RecordMapping.ToRecord(entity);
            return mapped.IsFailure
                ? Result<CharacterRecord>.Fail(
                    BackupErrors.CorruptError($"The character in the backup cannot be read: {mapped.Error.Message}")
                )
                : Result<CharacterRecord>.Ok(mapped.Value);
        }
        catch (Exception exception) when (exception is DbException or DbUpdateException or InvalidOperationException)
        {
            return Result<CharacterRecord>.Fail(
                BackupErrors.DatabaseFailedError("The backup database could not be read: " + exception.Message)
            );
        }
    }

    private static async Task<Result<CharacterRecord?>> FindCharacterByOutcomeAsync(
        string connectionString,
        Guid characterId,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await using var context = new SqliteCryBitsDbContext(connectionString);
            var entity = await context
                .Characters.AsNoTracking()
                .SingleOrDefaultAsync(character => character.Id == characterId, cancellationToken)
                .ConfigureAwait(false);
            if (entity is null)
            {
                return Result<CharacterRecord?>.Ok(null);
            }

            var mapped = RecordMapping.ToRecord(entity);
            return mapped.IsFailure
                ? Result<CharacterRecord?>.Fail(
                    BackupErrors.DatabaseFailedError(
                        $"The character {characterId} in the target database cannot be read: {mapped.Error.Message}"
                    )
                )
                : Result<CharacterRecord?>.Ok(mapped.Value);
        }
        catch (Exception exception) when (exception is DbException or DbUpdateException or InvalidOperationException)
        {
            return Result<CharacterRecord?>.Fail(
                BackupErrors.DatabaseFailedError("The target database could not be read: " + exception.Message)
            );
        }
    }

    private static string NormalizeName(string name) => name.Trim().ToUpperInvariant();

    private static CharacterStateSummary ToSummary(CharacterRecord record)
    {
        var state = record.State;
        var inventory = FormatSlots(state.Inventory.Select(slot => (slot.Slot, slot.Item, slot.Amount)));
        var equipment = string.Join(
            ", ",
            state
                .Equipment.Where(slot => !slot.Item.IsEmpty)
                .OrderBy(slot => (int)slot.Slot)
                .Select(slot => $"{slot.Slot}={slot.Item.Value:D}x1")
        );
        if (equipment.Length == 0)
        {
            equipment = "(empty)";
        }

        return new CharacterStateSummary(
            record.Id,
            record.NameDisplay,
            state.Level,
            state.PlayedTicks,
            inventory,
            equipment,
            record.Version,
            record.UpdatedAt,
            state.Zone.Value.ToString("D", CultureInfo.InvariantCulture),
            state.Map.Value.ToString("D", CultureInfo.InvariantCulture),
            state.Sections.ToImmutableDictionary(
                section => section.Name,
                section => section.Data,
                StringComparer.Ordinal
            )
        );
    }

    private static string FormatSlots(IEnumerable<(int Slot, ContentId<ItemDefinition> Item, int Amount)> slots)
    {
        var parts = new List<string>();
        foreach (var slot in slots)
        {
            if (slot.Amount > 0 && !slot.Item.IsEmpty)
            {
                parts.Add(
                    $"{slot.Slot.ToString(CultureInfo.InvariantCulture)}:{slot.Item.Value:D}x{slot.Amount.ToString(CultureInfo.InvariantCulture)}"
                );
            }
        }

        return parts.Count == 0 ? "(empty)" : string.Join(", ", parts);
    }

    private static ImmutableArray<string> DescribeChanges(CharacterStateSummary? current, CharacterStateSummary backup)
    {
        if (current is null)
        {
            return [];
        }

        var changes = new List<string>();
        AddChange(changes, "level", current.Level, backup.Level);
        AddChange(changes, "played ticks", current.PlayedTicks, backup.PlayedTicks);
        AddChange(changes, "inventory", current.Inventory, backup.Inventory);
        AddChange(changes, "equipment", current.Equipment, backup.Equipment);
        AddChange(changes, "zone", current.Zone, backup.Zone);
        AddChange(changes, "map", current.Map, backup.Map);

        // Sections are each feature's own text, so only the ones that differ are named.
        changes.AddRange(
            current
                .Sections.Keys.Union(backup.Sections.Keys)
                .Where(name => current.Sections.GetValueOrDefault(name) != backup.Sections.GetValueOrDefault(name))
                .Order(StringComparer.Ordinal)
                .Select(name => $"{name} changed")
        );
        return [.. changes];
    }

    private static void AddChange<T>(List<string> changes, string label, T current, T backup)
    {
        if (!EqualityComparer<T>.Default.Equals(current, backup))
        {
            changes.Add($"{label} {current} -> {backup}");
        }
    }

    private static CryBitsDbContext CreateContext(string connectionString, PersistenceProvider provider) =>
        provider == PersistenceProvider.Sqlite
            ? new SqliteCryBitsDbContext(connectionString)
            : new PostgresCryBitsDbContext(connectionString);

    private static Result<string> SqliteDataSource(string connectionString)
    {
        try
        {
            var builder = new SqliteConnectionStringBuilder(connectionString);
            if (string.IsNullOrWhiteSpace(builder.DataSource) || builder.DataSource == ":memory:")
            {
                return Result<string>.Fail(
                    BackupErrors.InvalidRequestError("The SQLite connection string must name a database file.")
                );
            }

            return Result<string>.Ok(Path.GetFullPath(builder.DataSource));
        }
        catch (ArgumentException exception)
        {
            return Result<string>.Fail(
                BackupErrors.InvalidRequestError("The SQLite connection string is invalid: " + exception.Message)
            );
        }
    }

    /// <summary>The database file of a SQLite connection, or <see langword="null"/> for any other database.</summary>
    private static string? DatabaseFile(string connectionString, PersistenceProvider provider) =>
        provider == PersistenceProvider.Sqlite && SqliteDataSource(connectionString) is { IsSuccess: true } source
            ? source.Value
            : null;

    /// <summary>
    /// Whether a file is left out of the game files: an older backup, a server lock, or a database or one of its
    /// companions. The database is saved by its own consistent dump, and a lock is held open by the running server.
    /// </summary>
    private static bool IsDatabaseFile(string path, string? database)
    {
        if (
            path.EndsWith(ServerDatabaseLock.FileSuffix, StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(BackupFormat.Extension, StringComparison.OrdinalIgnoreCase)
        )
        {
            return true;
        }

        // A server holds a lock beside its database. That finds it even when the connection string names it
        // through another path; opening it here would drop SQLite's own locks and lose later saves.
        var companion = new[] { "-wal", "-shm", "-journal" }.FirstOrDefault(suffix =>
            path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
        );
        if (File.Exists((companion is null ? path : path[..^companion.Length]) + ServerDatabaseLock.FileSuffix))
        {
            return true;
        }

        if (database is null || !path.StartsWith(database, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var rest = path[database.Length..];
        return rest is "" or "-wal" or "-shm" or "-journal"
            || rest.StartsWith(".before-restore-", StringComparison.OrdinalIgnoreCase);
    }

    private static ImmutableArray<(string Relative, string Full)> CollectGameFiles(
        string root,
        IReadOnlyCollection<string> excludedFolders,
        string? database
    )
    {
        var files = new List<(string Relative, string Full)>();
        var excluded = excludedFolders.Select(Path.GetFullPath).Select(Path.TrimEndingDirectorySeparator).ToArray();

        Walk(root, root, files, excluded, database);
        return [.. files.OrderBy(file => file.Relative, StringComparer.Ordinal)];

        static void Walk(
            string root,
            string current,
            List<(string Relative, string Full)> files,
            string[] excluded,
            string? database
        )
        {
            foreach (var directory in Directory.EnumerateDirectories(current))
            {
                var full = Path.GetFullPath(directory);
                if (IsExcluded(full, excluded))
                {
                    continue;
                }

                var info = new DirectoryInfo(directory);
                if (info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    continue;
                }

                Walk(root, directory, files, excluded, database);
            }

            foreach (var file in Directory.EnumerateFiles(current))
            {
                var full = Path.GetFullPath(file);
                if (IsExcluded(full, excluded) || IsDatabaseFile(full, database))
                {
                    continue;
                }

                var relative = Path.GetRelativePath(root, full).Replace('\\', '/');
                files.Add((relative, full));
            }
        }

        static bool IsExcluded(string path, string[] excluded)
        {
            foreach (var folder in excluded)
            {
                if (
                    path.Equals(folder, StringComparison.Ordinal)
                    || path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                )
                {
                    return true;
                }
            }

            return false;
        }
    }

    private static string Fingerprint(IEnumerable<BackupFileEntry> gameEntries)
    {
        var builder = new StringBuilder();
        foreach (var entry in gameEntries.OrderBy(entry => entry.Path, StringComparer.Ordinal))
        {
            var relative = entry.Path.StartsWith(BackupFormat.GameFolder, StringComparison.Ordinal)
                ? entry.Path[BackupFormat.GameFolder.Length..]
                : entry.Path;
            builder.Append(relative).Append(':').Append(entry.Sha256).Append('\n');
        }

        return builder.Length == 0 ? string.Empty : BackupPackage.HashText(builder.ToString());
    }

    private static void WriteZip(string zipPath, BackupManifest manifest, string work)
    {
        using var stream = File.Create(zipPath);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        var manifestEntry = archive.CreateEntry(BackupFormat.ManifestEntry, CompressionLevel.Optimal);
        using (var writer = manifestEntry.Open())
        {
            JsonSerializer.Serialize(writer, manifest, BackupJsonContext.Default.BackupManifest);
        }

        foreach (var file in manifest.Files)
        {
            var source = Path.Combine(work, file.Path.Replace('/', Path.DirectorySeparatorChar));
            var entry = archive.CreateEntry(file.Path, CompressionLevel.Fastest);
            using var output = entry.Open();
            using var input = File.OpenRead(source);
            input.CopyTo(output);
        }
    }

    private static string UniqueBackupPath(string folder, DateTimeOffset createdAt)
    {
        var stamp = createdAt.UtcDateTime.ToString("yyyyMMddTHHmmssfff", CultureInfo.InvariantCulture);
        var ticks = createdAt.UtcTicks.ToString(CultureInfo.InvariantCulture);
        var baseName = $"backup-{stamp}Z-{ticks}";
        var path = Path.Combine(folder, baseName + BackupFormat.Extension);
        var suffix = 1;
        while (File.Exists(path))
        {
            path = Path.Combine(
                folder,
                $"{baseName}-{suffix.ToString(CultureInfo.InvariantCulture)}{BackupFormat.Extension}"
            );
            suffix++;
        }

        return path;
    }

    private static (int Kept, int Removed) ApplyRetention(string folder, int keep)
    {
        var backups = List(folder);
        var removed = 0;
        for (var index = keep; index < backups.Length; index++)
        {
            if (TryDelete(backups[index].Path))
            {
                removed++;
            }
        }

        return (Math.Min(keep, backups.Length), removed);
    }

    private static bool TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
                return true;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A file still open on another platform is left alone; retention is best-effort.
        }

        return false;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A temporary folder still held open is left to the system.
        }
    }

    private sealed record LoadedBackup(byte[] Zip, BackupManifest Manifest, BackupVerification Verification);

    private sealed record LiveDatabase(
        int Accounts,
        ImmutableArray<CharacterRecord> Characters,
        DateTimeOffset? LatestUpdate
    );

    private sealed record BackupDatabase(int Accounts, ImmutableArray<CharacterRecord> Characters);

    /// <summary>Reports whether a SQLite database at the given connection string has a CryBits schema.</summary>
    /// <param name="connectionString">The SQLite connection string.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>Success when the database can be opened and holds the schema tables.</returns>
    public static Task<Result> CheckSchemaAsync(
        string connectionString,
        CancellationToken cancellationToken = default
    ) => CheckSchemaCoreAsync(connectionString, cancellationToken);
}
