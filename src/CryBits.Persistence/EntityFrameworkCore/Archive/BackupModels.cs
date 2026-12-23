using CryBits.Persistence.EntityFrameworkCore;

namespace CryBits.Persistence.Backup;

/// <summary>The file name extension of a CryBits backup package.</summary>
public static class BackupFormat
{
    /// <summary>The extension of a backup file.</summary>
    public const string Extension = ".cbbackup";

    /// <summary>The file name of the manifest stored first inside every package.</summary>
    public const string ManifestEntry = "manifest.json";

    /// <summary>The folder inside the package holding the database dump.</summary>
    public const string DatabaseFolder = "database/";

    /// <summary>The folder inside the package holding the game folder files.</summary>
    public const string GameFolder = "game/";

    /// <summary>The database entry name for a SQLite backup.</summary>
    public const string SqliteDatabaseEntry = "database/crybits.db";

    /// <summary>The database entry name for a PostgreSQL plain dump.</summary>
    public const string PostgresDatabaseEntry = "database/crybits.sql";
}

/// <summary>One file recorded in a backup manifest.</summary>
/// <param name="Path">The entry path inside the package, with forward slashes.</param>
/// <param name="Sha256">The lowercase hex SHA-256 of the file content.</param>
/// <param name="Bytes">The file size in bytes.</param>
public sealed record BackupFileEntry(string Path, string Sha256, long Bytes);

/// <summary>
/// The manifest written into every backup package.
/// </summary>
/// <remarks>
/// The manifest records what was captured so a restore can verify the archive before touching a live
/// server: the engine and database schema it came from, the game folder fingerprint, and the checksum
/// of every file.
/// </remarks>
/// <param name="FormatVersion">The package format version.</param>
/// <param name="CreatedAt">When the backup was taken.</param>
/// <param name="EngineVersion">The engine version that took the backup.</param>
/// <param name="Provider">The database provider name (<c>sqlite</c> or <c>postgres</c>).</param>
/// <param name="DatabaseSchema">The newest applied database migration, or a provider note when unknown.</param>
/// <param name="DatabaseEntry">The package entry holding the database dump.</param>
/// <param name="GameFolder">The original game folder name, or an empty string when none was backed up.</param>
/// <param name="GameFingerprint">The SHA-256 over the game folder's relative file list, or an empty string.</param>
/// <param name="Files">Every backed-up file with its checksum.</param>
public sealed record BackupManifest(
    int FormatVersion,
    DateTimeOffset CreatedAt,
    string EngineVersion,
    string Provider,
    string DatabaseSchema,
    string DatabaseEntry,
    string GameFolder,
    string GameFingerprint,
    BackupFileEntry[] Files)
{
    /// <summary>The package format version this build writes and reads.</summary>
    public const int CurrentFormatVersion = 1;

    /// <summary>Whether the manifest uses the supported format version.</summary>
    public bool IsSupported => FormatVersion == CurrentFormatVersion;

    /// <summary>The total size of every file recorded in the manifest.</summary>
    public long TotalBytes
    {
        get
        {
            long total = 0;
            foreach (var file in Files)
            {
                total += file.Bytes;
            }

            return total;
        }
    }
}

/// <summary>A request to take a backup.</summary>
public sealed record BackupRequest
{
    /// <summary>The default number of backups kept in the output folder.</summary>
    public const int DefaultKeep = 10;

    /// <summary>The database connection string to back up.</summary>
    public required string Database { get; init; }

    /// <summary>The database provider.</summary>
    public PersistenceProvider Provider { get; init; } = PersistenceProvider.Sqlite;

    /// <summary>The compiled game folder to include, or <see langword="null"/> to back up only the database.</summary>
    public string? GameFolder { get; init; }

    /// <summary>The folder that receives the backup file.</summary>
    public required string OutputFolder { get; init; }

    /// <summary>How many backups to keep in <see cref="OutputFolder"/>; the oldest are removed.</summary>
    public int Keep { get; init; } = DefaultKeep;

    /// <summary>An optional second folder that receives an identical copy.</summary>
    public string? CopyTo { get; init; }

    /// <summary>An optional password; when set the package is encrypted with AES-256-GCM.</summary>
    public string? Password { get; init; }
}

/// <summary>The outcome of verifying a backup package.</summary>
/// <param name="Path">The backup file path.</param>
/// <param name="Bytes">The backup file size.</param>
/// <param name="Encrypted">Whether the package is password protected.</param>
/// <param name="Manifest">The manifest read from the package.</param>
/// <param name="Accounts">The number of account rows in a checked SQLite backup.</param>
/// <param name="Characters">The number of character rows in a checked SQLite backup.</param>
/// <param name="Parties">The number of party rows in a checked SQLite backup.</param>
/// <param name="DatabaseChecked">Whether the database dump was opened and read.</param>
/// <param name="Summary">A one-line human-readable summary.</param>
public sealed record BackupVerification(
    string Path,
    long Bytes,
    bool Encrypted,
    BackupManifest Manifest,
    int Accounts,
    int Characters,
    int Parties,
    bool DatabaseChecked,
    string Summary);

/// <summary>The outcome of taking a backup.</summary>
/// <param name="Path">The created backup file.</param>
/// <param name="Bytes">The backup file size.</param>
/// <param name="Encrypted">Whether the package is password protected.</param>
/// <param name="Kept">How many backups remain in the output folder.</param>
/// <param name="RemovedOld">How many older backups were removed to meet the retention limit.</param>
/// <param name="CopiedTo">The second copy path, or <see langword="null"/> when no copy was requested.</param>
/// <param name="Verification">The result of reading the backup back.</param>
public sealed record BackupResult(
    string Path,
    long Bytes,
    bool Encrypted,
    int Kept,
    int RemovedOld,
    string? CopiedTo,
    BackupVerification Verification);

/// <summary>A request to restore a backup into a new or empty folder.</summary>
public sealed record RestoreToFolderRequest
{
    /// <summary>The backup file to restore.</summary>
    public required string BackupPath { get; init; }

    /// <summary>The backup password, or <see langword="null"/> when the backup is not protected.</summary>
    public string? Password { get; init; }

    /// <summary>The folder that receives the database and game files.</summary>
    public required string TargetFolder { get; init; }

    /// <summary>Whether an existing non-empty folder may be overwritten.</summary>
    public bool Force { get; init; }
}

/// <summary>The outcome of restoring a backup into a folder.</summary>
/// <param name="TargetFolder">The folder that received the files.</param>
/// <param name="DatabasePath">The restored database file, or <see langword="null"/> for a PostgreSQL dump.</param>
/// <param name="GameFiles">How many game files were written.</param>
/// <param name="Accounts">The number of accounts in a checked restored database.</param>
/// <param name="Characters">The number of characters in a checked restored database.</param>
/// <param name="Verification">The verification of the backup that was restored.</param>
public sealed record RestoreToFolderResult(
    string TargetFolder,
    string? DatabasePath,
    int GameFiles,
    int Accounts,
    int Characters,
    BackupVerification Verification);

/// <summary>A request to restore a backup over a live database in place.</summary>
public sealed record RestoreInPlaceRequest
{
    /// <summary>The backup file to restore.</summary>
    public required string BackupPath { get; init; }

    /// <summary>The backup password, or <see langword="null"/> when the backup is not protected.</summary>
    public string? Password { get; init; }

    /// <summary>The target database connection string.</summary>
    public required string TargetDatabase { get; init; }

    /// <summary>The target database provider.</summary>
    public PersistenceProvider Provider { get; init; } = PersistenceProvider.Sqlite;

    /// <summary>An optional target game folder that receives the backed-up game files.</summary>
    public string? TargetGameFolder { get; init; }

    /// <summary>Whether the restore is confirmed; without it the operation only describes what is lost.</summary>
    public bool Force { get; init; }
}

/// <summary>The outcome of planning or applying an in-place restore.</summary>
/// <param name="Applied">Whether the target was replaced.</param>
/// <param name="Warning">What is lost by restoring, in words.</param>
/// <param name="DatabaseTarget">The replaced database location, or <see langword="null"/> when not applied.</param>
/// <param name="SafetyCopyPath">The copy of the replaced SQLite database, or <see langword="null"/>.</param>
/// <param name="GameFilesRestored">How many game files were written into the target game folder.</param>
/// <param name="Verification">The verification of the backup.</param>
public sealed record RestoreInPlaceResult(
    bool Applied,
    string Warning,
    string? DatabaseTarget,
    string? SafetyCopyPath,
    int GameFilesRestored,
    BackupVerification Verification);

/// <summary>The readable comparison of one character's state at two moments.</summary>
/// <param name="CharacterId">The character identity.</param>
/// <param name="Name">The display name.</param>
/// <param name="Level">The level.</param>
/// <param name="Experience">The experience.</param>
/// <param name="PlayedTicks">The played time in authoritative ticks.</param>
/// <param name="Inventory">A readable inventory summary.</param>
/// <param name="Equipment">A readable equipment summary.</param>
/// <param name="Version">The row version.</param>
/// <param name="UpdatedAt">When the row was last written.</param>
/// <param name="Zone">The saved zone.</param>
/// <param name="Map">The saved map.</param>
public sealed record CharacterStateSummary(
    Guid CharacterId,
    string Name,
    int Level,
    long Experience,
    long PlayedTicks,
    string Inventory,
    string Equipment,
    long Version,
    DateTimeOffset UpdatedAt,
    string Zone,
    string Map);

/// <summary>A request to compare or restore one character from a backup.</summary>
public sealed record CharacterRestoreRequest
{
    /// <summary>The backup file.</summary>
    public required string BackupPath { get; init; }

    /// <summary>The backup password, or <see langword="null"/> when the backup is not protected.</summary>
    public string? Password { get; init; }

    /// <summary>The target database connection string.</summary>
    public required string TargetDatabase { get; init; }

    /// <summary>The target database provider.</summary>
    public PersistenceProvider Provider { get; init; } = PersistenceProvider.Sqlite;

    /// <summary>The character identity or display name to find in the backup.</summary>
    public required string Character { get; init; }

    /// <summary>Whether to write the backup copy; <see langword="false"/> only compares.</summary>
    public bool Apply { get; init; }
}

/// <summary>The comparison and outcome of a single-character restore.</summary>
/// <param name="CharacterId">The character identity.</param>
/// <param name="Backup">The character state in the backup.</param>
/// <param name="Current">The character state in the target database, or <see langword="null"/> when absent.</param>
/// <param name="Changes">The readable differences between the current and backed-up state.</param>
/// <param name="Warning">What is lost by applying the restore.</param>
/// <param name="Applied">Whether the target row was replaced.</param>
/// <param name="NewVersion">The row version after the restore, or <see langword="null"/> when not applied.</param>
/// <param name="Verification">The verification of the backup.</param>
public sealed record CharacterRestoreResult(
    Guid CharacterId,
    CharacterStateSummary Backup,
    CharacterStateSummary? Current,
    string[] Changes,
    string Warning,
    bool Applied,
    long? NewVersion,
    BackupVerification Verification);

/// <summary>One backup file found in a folder.</summary>
/// <param name="Path">The backup file path.</param>
/// <param name="Bytes">The file size.</param>
/// <param name="ModifiedAt">When the file was last written.</param>
public sealed record BackupFileInfo(string Path, long Bytes, DateTimeOffset ModifiedAt);
