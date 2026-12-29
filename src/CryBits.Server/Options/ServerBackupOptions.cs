using System.Globalization;
using CryBits.Persistence.EntityFrameworkCore;

namespace CryBits.Server.Options;

/// <summary>
/// Automatic backup settings for a running server.
/// </summary>
/// <remarks>
/// Backups are optional: a game may switch them off, in which case nothing is written and the health
/// payload reports no backup. The default keeps a backup every six hours and the newest ten, beside the
/// SQLite database. A backup taken before a version change or a migration is recorded with the same
/// settings.
/// </remarks>
public sealed record ServerBackupOptions
{
    /// <summary>The default number of hours between automatic backups.</summary>
    public const int DefaultIntervalHours = 6;

    /// <summary>The default number of backups kept in the backup folder.</summary>
    public const int DefaultKeep = 10;

    /// <summary>The default backup folder name beside a SQLite database.</summary>
    public const string DefaultFolderName = "backups";

    /// <summary>Whether automatic backups run at all.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>How many hours between automatic backups.</summary>
    public int IntervalHours { get; init; } = DefaultIntervalHours;

    /// <summary>How many backups to keep in the backup folder.</summary>
    public int Keep { get; init; } = DefaultKeep;

    /// <summary>The backup folder, or empty to place <c>backups</c> beside a SQLite database file.</summary>
    public string Folder { get; init; } = string.Empty;

    /// <summary>An optional second folder that receives a copy of every backup.</summary>
    public string CopyTo { get; init; } = string.Empty;

    /// <summary>An optional password that encrypts every automatic backup.</summary>
    public string Password { get; init; } = string.Empty;

    /// <summary>Resolves the folder that receives automatic backups.</summary>
    /// <param name="server">The server options that name the database and game folder.</param>
    /// <returns>The absolute backup folder.</returns>
    public string ResolveFolder(ServerOptions server)
    {
        ArgumentNullException.ThrowIfNull(server);

        if (!string.IsNullOrWhiteSpace(Folder))
        {
            return Path.GetFullPath(Folder);
        }

        if (server.Persistence.Provider == PersistenceProvider.Sqlite)
        {
            var connection = server.ResolveConnectionString();
            foreach (var part in connection.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var separator = part.IndexOf('=', StringComparison.Ordinal);
                if (separator <= 0)
                {
                    continue;
                }

                var key = part[..separator].Trim();
                if (
                    !key.Equals("Data Source", StringComparison.OrdinalIgnoreCase)
                    && !key.Equals("DataSource", StringComparison.OrdinalIgnoreCase)
                    && !key.Equals("Filename", StringComparison.OrdinalIgnoreCase)
                )
                {
                    continue;
                }

                var value = part[(separator + 1)..].Trim().Trim('"');
                if (
                    value.Length > 0
                    && value != ":memory:"
                    && !value.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
                )
                {
                    var full = Path.GetFullPath(value);
                    var directory = Path.GetDirectoryName(full);
                    if (!string.IsNullOrWhiteSpace(directory))
                    {
                        return Path.Combine(directory, DefaultFolderName);
                    }
                }
            }
        }

        return Path.GetFullPath(DefaultFolderName);
    }

    /// <inheritdoc />
    public override string ToString() =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"enabled={Enabled}, intervalHours={IntervalHours}, keep={Keep}, password=***"
        );
}
