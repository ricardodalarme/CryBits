using System.Collections.Immutable;
using System.Reflection;
using CryBits.Core.Results;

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
    public Task<Result<BackupResult>> CreateAsync(
        BackupRequest request,
        CancellationToken cancellationToken = default
    ) => BackupCreator.CreateAsync(request, _timeProvider, cancellationToken);

    /// <summary>Verifies that a backup package can be read and its contents match the manifest.</summary>
    /// <param name="backupPath">The backup file.</param>
    /// <param name="password">The password, or <see langword="null"/> when the package is not protected.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The verification summary, or the reason the backup is unusable.</returns>
    public Task<Result<BackupVerification>> VerifyAsync(
        string backupPath,
        string? password = null,
        CancellationToken cancellationToken = default
    ) => BackupVerifier.VerifyAsync(backupPath, password, cancellationToken);

    /// <summary>Reads the manifest of a backup without checking every file checksum.</summary>
    /// <param name="backupPath">The backup file.</param>
    /// <param name="password">The password, or <see langword="null"/> when the package is not protected.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The manifest, or a stable failure.</returns>
    public Task<Result<BackupManifest>> ReadManifestAsync(
        string backupPath,
        string? password = null,
        CancellationToken cancellationToken = default
    ) => BackupVerifier.ReadManifestAsync(backupPath, password, cancellationToken);

    /// <summary>Reports whether a database has a CryBits schema with at least one account or character.</summary>
    /// <param name="connectionString">The database connection string.</param>
    /// <param name="provider">The database provider.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>True when there is data to back up; false for a missing or empty database.</returns>
    public static Task<Result<bool>> HasDataAsync(
        string connectionString,
        PersistenceProvider provider,
        CancellationToken cancellationToken = default
    ) => BackupVerifier.HasDataAsync(connectionString, provider, cancellationToken);

    /// <summary>Restores a backup into a new or empty folder, suitable for a test server.</summary>
    /// <param name="request">The backup and target folder.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>What was restored, or a stable failure.</returns>
    public Task<Result<RestoreToFolderResult>> RestoreToFolderAsync(
        RestoreToFolderRequest request,
        CancellationToken cancellationToken = default
    ) => BackupRestorer.RestoreToFolderAsync(request, cancellationToken);

    /// <summary>Describes or applies a restore over a live database.</summary>
    /// <param name="request">The backup, target, and whether the restore is confirmed.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The warning and, when confirmed, what was replaced.</returns>
    public Task<Result<RestoreInPlaceResult>> RestoreInPlaceAsync(
        RestoreInPlaceRequest request,
        CancellationToken cancellationToken = default
    ) => BackupRestorer.RestoreInPlaceAsync(request, _timeProvider, cancellationToken);

    /// <summary>Compares one character in a backup with the target database and optionally restores it.</summary>
    /// <param name="request">The backup, character, target database, and whether to apply.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The comparison, warning, and whether the row was replaced.</returns>
    public Task<Result<CharacterRestoreResult>> RestoreCharacterAsync(
        CharacterRestoreRequest request,
        CancellationToken cancellationToken = default
    ) => BackupRestorer.RestoreCharacterAsync(request, cancellationToken);

    /// <summary>Lists the backup files in a folder, newest first.</summary>
    /// <param name="folder">The folder to scan.</param>
    /// <returns>The backup files, or an empty list when the folder does not exist.</returns>
    public static ImmutableArray<BackupFileInfo> List(string folder) => BackupFiles.List(folder);

    /// <summary>Computes the fingerprint of a game folder from its relative file list and content hashes.</summary>
    /// <param name="folder">The game folder.</param>
    /// <param name="excludedFolders">Folders inside it to ignore, such as a backup destination.</param>
    /// <param name="databaseFile">The SQLite database file to ignore when it lies inside the folder.</param>
    /// <returns>The lowercase hex fingerprint, or an empty string when the folder is absent or empty.</returns>
    public static string FingerprintGameFolder(
        string folder,
        IReadOnlyCollection<string>? excludedFolders = null,
        string? databaseFile = null
    ) => BackupFiles.FingerprintGameFolder(folder, excludedFolders, databaseFile);

    /// <summary>Reports whether a SQLite database at the given connection string has a CryBits schema.</summary>
    /// <param name="connectionString">The SQLite connection string.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>Success when the database can be opened and holds the schema tables.</returns>
    public static Task<Result> CheckSchemaAsync(
        string connectionString,
        CancellationToken cancellationToken = default
    ) => BackupSqliteDatabase.CheckSchemaAsync(connectionString, cancellationToken);
}
