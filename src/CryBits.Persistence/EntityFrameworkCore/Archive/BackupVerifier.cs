using System.Collections.Immutable;
using System.Data.Common;
using System.IO.Compression;
using CryBits.Core.Results;
using CryBits.Persistence.Records;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Persistence.EntityFrameworkCore.Archive;

/// <summary>
/// Opens, verifies and inspects backup packages and checks whether a database holds data.
/// </summary>
public static class BackupVerifier
{
    internal sealed record LoadedBackup(
        BackupPackage.OpenedPackage Package,
        BackupManifest Manifest,
        BackupVerification Verification
    ) : IDisposable
    {
        public void Dispose() => Package.Dispose();
    }

    /// <summary>Verifies that a backup package can be read and its contents match the manifest.</summary>
    /// <param name="backupPath">The backup file.</param>
    /// <param name="password">The password, or <see langword="null"/> when the package is not protected.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The verification summary, or the reason the backup is unusable.</returns>
    public static async Task<Result<BackupVerification>> VerifyAsync(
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
        if (loaded.IsFailure)
        {
            return Result<BackupVerification>.Fail(loaded.Error);
        }

        using var owned = loaded.Value;
        return Result<BackupVerification>.Ok(owned.Verification);
    }

    /// <summary>Reads the manifest of a backup without checking every file checksum.</summary>
    /// <param name="backupPath">The backup file.</param>
    /// <param name="password">The password, or <see langword="null"/> when the package is not protected.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The manifest, or a stable failure.</returns>
    public static async Task<Result<BackupManifest>> ReadManifestAsync(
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

        var opened = await BackupPackage.OpenAsync(backupPath, password, cancellationToken).ConfigureAwait(false);
        if (opened.IsFailure)
        {
            return Result<BackupManifest>.Fail(opened.Error);
        }

        using var package = opened.Value;
        try
        {
            using var archive = new ZipArchive(package.ZipStream, ZipArchiveMode.Read, leaveOpen: true);
            return BackupPackage.ReadManifest(archive);
        }
        catch (InvalidDataException exception)
        {
            return Result<BackupManifest>.Fail(
                BackupErrors.InvalidFormatError("The backup archive is damaged: " + exception.Message)
            );
        }
    }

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
            var dataSource = BackupSqliteDatabase.DataSource(connectionString);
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
                var tables = await BackupSqliteDatabase
                    .ReadTablesAsync(context, cancellationToken)
                    .ConfigureAwait(false);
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

    internal static async Task<Result<LoadedBackup>> LoadAndVerifyAsync(
        string backupPath,
        string? password,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(backupPath) || !File.Exists(backupPath))
        {
            return Result<LoadedBackup>.Fail(BackupErrors.NotFoundError($"The backup '{backupPath}' does not exist."));
        }

        var opened = await BackupPackage.OpenAsync(backupPath, password, cancellationToken).ConfigureAwait(false);
        if (opened.IsFailure)
        {
            return Result<LoadedBackup>.Fail(opened.Error);
        }

        var package = opened.Value;
        var transferred = false;
        try
        {
            using var archive = new ZipArchive(package.ZipStream, ZipArchiveMode.Read, leaveOpen: true);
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
                    package.PackageBytes,
                    package.Encrypted,
                    cancellationToken
                )
                .ConfigureAwait(false);
            if (verification.IsFailure)
            {
                return Result<LoadedBackup>.Fail(verification.Error);
            }

            package.ZipStream.Position = 0;
            transferred = true;
            return Result<LoadedBackup>.Ok(new LoadedBackup(package, manifest, verification.Value));
        }
        catch (InvalidDataException exception)
        {
            return Result<LoadedBackup>.Fail(
                BackupErrors.InvalidFormatError("The backup archive is damaged: " + exception.Message)
            );
        }
        finally
        {
            if (!transferred)
            {
                package.Dispose();
            }
        }
    }

    internal static async Task<Result<ImmutableArray<CharacterRecord>>> ReadCharactersAsync(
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

    internal static CryBitsDbContext CreateContext(string connectionString, PersistenceProvider provider) =>
        provider == PersistenceProvider.Sqlite
            ? new SqliteCryBitsDbContext(connectionString)
            : new PostgresCryBitsDbContext(connectionString);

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
            var tables = await BackupSqliteDatabase.ReadTablesAsync(context, cancellationToken).ConfigureAwait(false);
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
            BackupFiles.TryDeleteDirectory(temp);
        }
    }
}
