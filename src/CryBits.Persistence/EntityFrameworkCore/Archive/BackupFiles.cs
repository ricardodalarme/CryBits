using System.Collections.Immutable;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace CryBits.Persistence.EntityFrameworkCore.Archive;

/// <summary>
/// Scans game and backup folders, writes zip payloads, and cleans up temporary backup files.
/// </summary>
public static class BackupFiles
{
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

    /// <summary>The database file of a SQLite connection, or <see langword="null"/> for any other database.</summary>
    /// <param name="connectionString">The database connection string.</param>
    /// <param name="provider">The database provider.</param>
    /// <returns>The full SQLite file path, or <see langword="null"/> when not applicable.</returns>
    public static string? DatabaseFile(string connectionString, PersistenceProvider provider) =>
        provider == PersistenceProvider.Sqlite
        && BackupSqliteDatabase.DataSource(connectionString) is { IsSuccess: true } source
            ? source.Value
            : null;

    /// <summary>
    /// Whether a file is left out of the game files: an older backup, a server lock, or a database or one of its
    /// companions. The database is saved by its own consistent dump, and a lock is held open by the running server.
    /// </summary>
    internal static bool IsDatabaseFile(string path, string? database)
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

    internal static ImmutableArray<(string Relative, string Full)> CollectGameFiles(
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

    internal static string Fingerprint(IEnumerable<BackupFileEntry> gameEntries)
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

    internal static void WriteZip(string zipPath, BackupManifest manifest, string work)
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

    internal static string UniqueBackupPath(string folder, DateTimeOffset createdAt)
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

    internal static bool TryDelete(string path)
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

    internal static void TryDeleteDirectory(string path)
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
}
