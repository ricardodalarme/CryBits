using System.Collections.Immutable;
using System.Data.Common;
using System.IO.Compression;
using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore.Mapping;
using CryBits.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Persistence.EntityFrameworkCore.Archive;

/// <summary>
/// Opens, verifies and inspects backup packages and checks whether a database holds data.
/// </summary>
internal static class BackupVerifier
{
    public sealed record LoadedBackup(byte[] Zip, BackupManifest Manifest, BackupVerification Verification);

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
        return loaded.IsFailure
            ? Result<BackupVerification>.Fail(loaded.Error)
            : Result<BackupVerification>.Ok(loaded.Value.Verification);
    }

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

    public static async Task<Result<LoadedBackup>> LoadAndVerifyAsync(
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

    public static async Task<Result<ImmutableArray<CharacterRecord>>> ReadCharactersAsync(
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

    public static CryBitsDbContext CreateContext(string connectionString, PersistenceProvider provider) =>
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
