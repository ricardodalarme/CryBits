using System.Collections.Immutable;
using System.Data.Common;
using System.Globalization;
using System.IO.Compression;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Core.Results;
using CryBits.Persistence.Records;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Persistence.EntityFrameworkCore.Archive;

/// <summary>
/// Restores backup packages to folders, over live databases, or for a single character.
/// </summary>
public static class BackupRestorer
{
    private const string ServerIsRunning = "The server is using this database. Stop it, then restore again.";

    /// <summary>Restores a backup into a new or empty folder, suitable for a test server.</summary>
    /// <param name="request">The backup and target folder.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>What was restored, or a stable failure.</returns>
    public static async Task<Result<RestoreToFolderResult>> RestoreToFolderAsync(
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

        var loaded = await BackupVerifier
            .LoadAndVerifyAsync(request.BackupPath, request.Password, cancellationToken)
            .ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result<RestoreToFolderResult>.Fail(loaded.Error);
        }

        using var backup = loaded.Value;
        var staging = Directory.CreateTempSubdirectory("crybits-restore-").FullName;
        try
        {
            backup.Package.ZipStream.Position = 0;
            using var archive = new ZipArchive(backup.Package.ZipStream, ZipArchiveMode.Read, leaveOpen: true);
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
                    || BackupFiles.IsDatabaseFile(relative, database: null)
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
            BackupFiles.TryDeleteDirectory(staging);
        }
    }

    /// <summary>Describes or applies a restore over a live database.</summary>
    /// <param name="request">The backup, target, and whether the restore is confirmed.</param>
    /// <param name="timeProvider">The clock used for safety-copy names, or <see langword="null"/> for the system clock.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The warning and, when confirmed, what was replaced.</returns>
    public static async Task<Result<RestoreInPlaceResult>> RestoreInPlaceAsync(
        RestoreInPlaceRequest request,
        TimeProvider? timeProvider = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        timeProvider ??= TimeProvider.System;

        if (string.IsNullOrWhiteSpace(request.TargetDatabase))
        {
            return Result<RestoreInPlaceResult>.Fail(
                BackupErrors.InvalidRequestError("A target database connection string is required.")
            );
        }

        var loaded = await BackupVerifier
            .LoadAndVerifyAsync(request.BackupPath, request.Password, cancellationToken)
            .ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result<RestoreInPlaceResult>.Fail(loaded.Error);
        }

        using var backup = loaded.Value;
        if (
            backup.Manifest.Provider == "sqlite" && request.Provider != PersistenceProvider.Sqlite
            || backup.Manifest.Provider == "postgres" && request.Provider != PersistenceProvider.Postgres
        )
        {
            return Result<RestoreInPlaceResult>.Fail(
                BackupErrors.InvalidRequestError(
                    $"The backup is from the {backup.Manifest.Provider} provider, not {request.Provider}."
                )
            );
        }

        var warning = await DescribeLossAsync(backup, request.TargetDatabase, request.Provider, cancellationToken)
            .ConfigureAwait(false);
        if (!request.Force)
        {
            return Result<RestoreInPlaceResult>.Ok(
                new RestoreInPlaceResult(false, warning, null, null, 0, backup.Verification)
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
            backup.Package.ZipStream.Position = 0;
            using var archive = new ZipArchive(backup.Package.ZipStream, ZipArchiveMode.Read, leaveOpen: true);
            var extracted = BackupPackage.ExtractTo(archive, staging);
            if (extracted.IsFailure)
            {
                return Result<RestoreInPlaceResult>.Fail(extracted.Error);
            }

            string? safetyCopy = null;
            string? databaseTarget;
            if (request.Provider == PersistenceProvider.Sqlite)
            {
                var databasePath = BackupSqliteDatabase.DataSource(request.TargetDatabase);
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
                        + timeProvider.GetUtcNow().UtcTicks.ToString(CultureInfo.InvariantCulture);
                    await BackupSqliteDatabase
                        .CopyBeforeRestoreAsync(targetPath, safetyCopy, cancellationToken)
                        .ConfigureAwait(false);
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
                BackupFiles.TryDelete(targetPath + "-wal");
                BackupFiles.TryDelete(targetPath + "-shm");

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
                var restored = await BackupPostgresDatabase
                    .RestoreDumpAsync(request.TargetDatabase, dumpPath, cancellationToken)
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
                var restoredDatabase = BackupFiles.DatabaseFile(request.TargetDatabase, request.Provider);
                if (Directory.Exists(gameStaging))
                {
                    foreach (var file in Directory.EnumerateFiles(gameStaging, "*", SearchOption.AllDirectories))
                    {
                        var relative = Path.GetRelativePath(gameStaging, file);
                        var destination = Path.Combine(gameTarget, relative);

                        // A backup may hold a raw copy of the database; it must not replace the restored one.
                        if (BackupFiles.IsDatabaseFile(destination, restoredDatabase))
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
            BackupFiles.TryDeleteDirectory(staging);
        }
    }

    /// <summary>Compares one character in a backup with the target database and optionally restores it.</summary>
    /// <param name="request">The backup, character, target database, and whether to apply.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The comparison, warning, and whether the row was replaced.</returns>
    public static async Task<Result<CharacterRestoreResult>> RestoreCharacterAsync(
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

        var loaded = await BackupVerifier
            .LoadAndVerifyAsync(request.BackupPath, request.Password, cancellationToken)
            .ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result<CharacterRestoreResult>.Fail(loaded.Error);
        }

        using var openedBackup = loaded.Value;
        if (openedBackup.Manifest.Provider != "sqlite")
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
            openedBackup.Package.ZipStream.Position = 0;
            using (var archive = new ZipArchive(openedBackup.Package.ZipStream, ZipArchiveMode.Read, leaveOpen: true))
            {
                var extracted = BackupPackage.ExtractTo(archive, staging);
                if (extracted.IsFailure)
                {
                    return Result<CharacterRestoreResult>.Fail(extracted.Error);
                }

                backupDatabase = Path.Combine(
                    staging,
                    openedBackup.Manifest.DatabaseEntry.Replace('/', Path.DirectorySeparatorChar)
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
            BackupFiles.TryDeleteDirectory(staging);
        }
    }

    private static async Task<Result<LiveDatabase>> ReadLiveDatabaseAsync(
        string connectionString,
        PersistenceProvider provider,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await using var context = BackupVerifier.CreateContext(connectionString, provider);
            var characters = await BackupVerifier.ReadCharactersAsync(context, cancellationToken).ConfigureAwait(false);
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
        BackupVerifier.LoadedBackup backup,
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
        BackupVerifier.LoadedBackup backup,
        CancellationToken cancellationToken
    )
    {
        var temp = Directory.CreateTempSubdirectory("crybits-compare-").FullName;
        try
        {
            backup.Package.ZipStream.Position = 0;
            using var archive = new ZipArchive(backup.Package.ZipStream, ZipArchiveMode.Read, leaveOpen: true);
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
            BackupFiles.TryDeleteDirectory(temp);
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

    private sealed record LiveDatabase(
        int Accounts,
        ImmutableArray<CharacterRecord> Characters,
        DateTimeOffset? LatestUpdate
    );

    private sealed record BackupDatabase(int Accounts, ImmutableArray<CharacterRecord> Characters);
}
