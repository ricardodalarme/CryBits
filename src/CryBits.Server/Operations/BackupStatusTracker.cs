using CryBits.Persistence.EntityFrameworkCore.Archive;

namespace CryBits.Server.Operations;

/// <summary>A point-in-time view of the last backup for health and operations.</summary>
/// <param name="LastBackupAt">When the newest known backup was taken, or <see langword="null"/> when none is known.</param>
/// <param name="LastBackupBytes">The size of the newest known backup, or zero.</param>
/// <param name="LastBackupPath">The path of the newest known backup, or an empty string.</param>
/// <param name="LastBackupProblem">The last backup failure, or an empty string when the last backup succeeded.</param>
public sealed record BackupStatusSnapshot(
    DateTimeOffset? LastBackupAt,
    long LastBackupBytes,
    string LastBackupPath,
    string LastBackupProblem
);

/// <summary>The read seam the runtime health reports backup status through.</summary>
public interface IBackupStatusSource
{
    /// <summary>Gets a consistent snapshot of the last backup and its problems.</summary>
    BackupStatusSnapshot Snapshot { get; }
}

/// <summary>
/// Holds the last known backup result for the health payload and the logs.
/// </summary>
/// <remarks>
/// The tracker is updated by the backup service off the tick thread and read by the health endpoint on
/// its own thread, so one gate covers every field.
/// </remarks>
public sealed class BackupStatusTracker : IBackupStatusSource
{
    private readonly Lock _gate = new();
    private DateTimeOffset? _lastBackupAt;
    private long _lastBackupBytes;
    private string _lastBackupPath = string.Empty;
    private string _lastBackupProblem = string.Empty;

    /// <inheritdoc />
    public BackupStatusSnapshot Snapshot
    {
        get
        {
            lock (_gate)
            {
                return new BackupStatusSnapshot(_lastBackupAt, _lastBackupBytes, _lastBackupPath, _lastBackupProblem);
            }
        }
    }

    /// <summary>Records a successful backup.</summary>
    /// <param name="result">The backup result.</param>
    public void RecordSuccess(BackupResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        lock (_gate)
        {
            _lastBackupAt = result.Verification.Manifest.CreatedAt;
            _lastBackupBytes = result.Bytes;
            _lastBackupPath = result.Path;
            _lastBackupProblem = string.Empty;
        }
    }

    /// <summary>Records a failed backup while keeping the last successful backup visible.</summary>
    /// <param name="problem">What went wrong, in words.</param>
    public void RecordFailure(string problem)
    {
        lock (_gate)
        {
            _lastBackupProblem = string.IsNullOrWhiteSpace(problem) ? "The backup failed." : problem;
        }
    }

    /// <summary>Seeds the status from a backup that already exists on disk.</summary>
    /// <param name="result">The newest existing backup result.</param>
    public void Seed(BackupResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        lock (_gate)
        {
            if (_lastBackupAt is { } existing && existing >= result.Verification.Manifest.CreatedAt)
            {
                return;
            }

            _lastBackupAt = result.Verification.Manifest.CreatedAt;
            _lastBackupBytes = result.Bytes;
            _lastBackupPath = result.Path;
        }
    }
}
