using CryBits.Core.Results;

namespace CryBits.Persistence.EntityFrameworkCore.Archive;

/// <summary>
/// Creates, verifies, copies and prunes backup packages.
/// </summary>
internal static class BackupCreator
{
    public static async Task<Result<BackupResult>> CreateAsync(
        BackupRequest request,
        TimeProvider timeProvider,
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
                var gameFiles = BackupFiles.CollectGameFiles(
                    gameFolder,
                    exclusions,
                    BackupFiles.DatabaseFile(request.Database, request.Provider)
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
                timeProvider.GetUtcNow(),
                BackupService.EngineVersion,
                request.Provider == PersistenceProvider.Sqlite ? "sqlite" : "postgres",
                dump.Value.Schema,
                databaseEntry,
                gameFolder is null ? string.Empty : Path.GetFileName(gameFolder),
                BackupFiles.Fingerprint(gameEntries),
                [.. manifestFiles.OrderBy(file => file.Path, StringComparer.Ordinal)]
            );

            var zipPath = Path.Combine(work, "payload.zip");
            BackupFiles.WriteZip(zipPath, manifest, work);
            var package = BackupPackage.Wrap(
                await File.ReadAllBytesAsync(zipPath, cancellationToken).ConfigureAwait(false),
                request.Password
            );

            Directory.CreateDirectory(outputFolder);
            var finalPath = BackupFiles.UniqueBackupPath(outputFolder, manifest.CreatedAt);
            var temporaryPath = finalPath + ".partial";
            await File.WriteAllBytesAsync(temporaryPath, package, cancellationToken).ConfigureAwait(false);
            File.Move(temporaryPath, finalPath, overwrite: false);

            var verified = await BackupVerifier
                .VerifyAsync(finalPath, request.Password, cancellationToken)
                .ConfigureAwait(false);
            if (verified.IsFailure)
            {
                BackupFiles.TryDelete(finalPath);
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
                    BackupFiles.TryDelete(copyPath);
                    BackupFiles.TryDelete(finalPath);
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
            BackupFiles.TryDeleteDirectory(work);
        }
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
            ? await BackupSqliteDatabase.DumpAsync(connectionString, folder, cancellationToken).ConfigureAwait(false)
            : await BackupPostgresDatabase.DumpAsync(connectionString, folder, cancellationToken).ConfigureAwait(false);
    }

    private static (int Kept, int Removed) ApplyRetention(string folder, int keep)
    {
        var backups = BackupFiles.List(folder);
        var removed = 0;
        for (var index = keep; index < backups.Length; index++)
        {
            if (BackupFiles.TryDelete(backups[index].Path))
            {
                removed++;
            }
        }

        return (Math.Min(keep, backups.Length), removed);
    }
}
