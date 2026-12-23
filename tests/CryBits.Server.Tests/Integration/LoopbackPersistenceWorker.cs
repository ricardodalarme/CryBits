using System.Threading.Channels;
using CryBits.Persistence.Models;
using CryBits.Server.Persistence;

namespace CryBits.Server.Tests.Integration;

/// <summary>
/// A persistence worker that owns a background loop, so a test can prove where the durable write ran.
/// </summary>
/// <remarks>
/// <para>
/// The real worker debounces, keeps one save in flight per character, and writes on its own loop; the
/// handoff (<see cref="TryEnqueue"/>) is the only call the tick makes. This fake reproduces that split: the
/// handoff is recorded, the write runs on whichever thread pumps the loop, and the test names its tick
/// thread so the two can be compared.
/// </para>
/// <para>
/// It is deliberately not a repository: a repository call is modelled by <see cref="Written"/>, which only
/// the loop appends to.
/// </para>
/// </remarks>
internal sealed class LoopbackPersistenceWorker : ICharacterPersistenceWorker
{
    /// <summary>The thread name a test gives its tick thread.</summary>
    public const string TickThreadName = "simulation-tick";

    private readonly Channel<CharacterRecord> _queue = Channel.CreateUnbounded<CharacterRecord>();
    private readonly List<CharacterRecord> _written = [];
    private long _pending;

    /// <summary>Whether the handoff accepted a snapshot on the tick thread.</summary>
    public bool EnqueuedOnTickThread { get; private set; }

    /// <summary>Whether a durable write ran on the tick thread.</summary>
    public bool WroteOnTickThread { get; private set; }

    /// <summary>The records the durable write applied.</summary>
    public IReadOnlyList<CharacterRecord> Written => _written;

    /// <summary>Whether the handoff accepts snapshots.</summary>
    public bool Accept { get; set; } = true;

    /// <summary>Drains every queued snapshot on the calling thread.</summary>
    /// <returns>The number of snapshots written.</returns>
    /// <remarks>
    /// Only for a test that asserts projection and played time; a test that cares where the durable write ran
    /// runs <see cref="RunAsync"/> instead.
    /// </remarks>
    public int Drain()
    {
        var written = 0;

        while (_queue.Reader.TryRead(out var record))
        {
            Write(record);
            Interlocked.Decrement(ref _pending);
            written++;
        }

        return written;
    }

    /// <inheritdoc />
    public int SavedCount => _written.Count;

    /// <inheritdoc />
    public int FailedCount { get; private set; }

    /// <inheritdoc />
    public Task RunAsync(CancellationToken cancellationToken) => PumpAsync(cancellationToken);

    /// <inheritdoc />
    public bool TryEnqueue(CharacterRecord record, bool disconnectPriority)
    {
        EnqueuedOnTickThread |= IsTickThread();

        if (!Accept)
        {
            return false;
        }

        if (!_queue.Writer.TryWrite(record))
        {
            return false;
        }

        Interlocked.Increment(ref _pending);
        return true;
    }

    public bool HasPending(Guid characterId) => false;

    /// <inheritdoc />
    public bool CanEnqueueTrades(int count) => Accept;

    /// <inheritdoc />
    public bool TryEnqueueJointSave(
        CharacterRecord first,
        CharacterRecord second,
        string changeType,
        string changeJson,
        Guid changeId,
        System.Collections.Immutable.ImmutableArray<CryBits.Persistence.Models.ItemHistoryRecord> history = default) => false;

    public bool IsJointSavePending(Guid changeId) => false;

    /// <inheritdoc />
    public async Task<bool> FlushAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        var deadline = timeout ?? TimeSpan.FromSeconds(5);
        var started = System.Diagnostics.Stopwatch.StartNew();

        while (Interlocked.Read(ref _pending) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (started.Elapsed > deadline)
            {
                FailedCount++;
                return false;
            }

            await Task.Delay(1, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    private async Task PumpAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (await _queue.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                while (_queue.Reader.TryRead(out var record))
                {
                    Write(record);
                    Interlocked.Decrement(ref _pending);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Cancellation is the requested stop.
        }
    }

    private void Write(CharacterRecord record)
    {
        WroteOnTickThread |= IsTickThread();
        _written.Add(record);
    }

    private static bool IsTickThread() =>
        string.Equals(Thread.CurrentThread.Name, TickThreadName, StringComparison.Ordinal);
}
