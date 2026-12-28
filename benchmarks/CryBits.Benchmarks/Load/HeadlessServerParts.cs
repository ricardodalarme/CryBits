using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Persistence.Models;
using CryBits.Server.Saving;
using CryBits.Server.Sessions;
using CryBits.Server.Zones;

namespace CryBits.Benchmarks.Load;

/// <summary>Counts snapshot payload bytes without copying or delaying the tick.</summary>
internal sealed class CountingSessionTransport : ISessionTransport
{
    /// <summary>Total snapshot payload bytes accepted since the last reset.</summary>
    internal long SnapshotBytes;

    /// <summary>Total snapshot payloads accepted since the last reset.</summary>
    internal long SnapshotCount;

    /// <summary>Total bytes accepted on every non-snapshot channel.</summary>
    internal long OtherBytes;

    /// <summary>True, as on the UDP transport a real game uses, so the run takes the same send path.</summary>
    public bool SupportsUnreliableSnapshots => true;

    /// <inheritdoc />
    public ValueTask SendAsync(
        ReadOnlyMemory<byte> payload,
        ChannelKind channel,
        DeliveryMode delivery,
        CancellationToken cancellationToken = default
    )
    {
        if (channel == ChannelKind.Snapshots)
        {
            SnapshotBytes += payload.Length;
            SnapshotCount++;
        }
        else
        {
            OtherBytes += payload.Length;
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask CloseAsync(SessionCloseReason reason, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    /// <summary>Resets the counters for the next measured tick.</summary>
    internal void ResetCounters()
    {
        SnapshotBytes = 0;
        SnapshotCount = 0;
        OtherBytes = 0;
    }
}

/// <summary>An in-memory character persistence worker with no database latency.</summary>
internal sealed class InMemoryPersistenceWorker : ICharacterPersistenceWorker
{
    private long _submitted;

    /// <inheritdoc />
    public int SavedCount => (int)Interlocked.Read(ref _submitted);

    /// <inheritdoc />
    public int FailedCount => 0;

    /// <summary>The number of records handed to the worker.</summary>
    internal long Submitted => Interlocked.Read(ref _submitted);

    /// <inheritdoc />
    public Task RunAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public bool TryEnqueue(CharacterRecord record, bool disconnectPriority)
    {
        Interlocked.Increment(ref _submitted);
        return true;
    }

    /// <inheritdoc />
    public bool HasPending(Guid characterId) => false;

    /// <inheritdoc />
    public bool CanEnqueueTrades(int count) => true;

    /// <inheritdoc />
    public bool TryEnqueueJointSave(
        CharacterRecord first,
        CharacterRecord second,
        string changeType,
        string changeJson,
        Guid changeId,
        System.Collections.Immutable.ImmutableArray<ItemHistoryRecord> history = default
    ) => true;

    /// <inheritdoc />
    public bool IsJointSavePending(Guid changeId) => false;

    /// <inheritdoc />
    public Task<bool> FlushAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(true);
}

/// <summary>A session manager backed by the headless actors the load runner creates.</summary>
internal sealed class HeadlessSessionManager : ISessionManager
{
    private readonly Dictionary<SessionId, SessionActor> _byId = [];

    /// <summary>The live actors in creation order.</summary>
    internal List<SessionActor> Live { get; } = [];

    /// <inheritdoc />
    public int Count => Live.Count;

    /// <inheritdoc />
    public IReadOnlyCollection<SessionActor> Sessions => Live;

    /// <inheritdoc />
    public bool HasFaulted => false;

    /// <inheritdoc />
    public int FaultedSessions => 0;

    /// <summary>Adds one live session actor.</summary>
    /// <param name="actor">The actor to register.</param>
    internal void Add(SessionActor actor)
    {
        Live.Add(actor);
        _byId.Add(actor.Id, actor);
    }

    /// <inheritdoc />
    public bool TryGet(SessionId id, out SessionActor actor) => _byId.TryGetValue(id, out actor!);

    /// <inheritdoc />
    public bool TryGetFrames(SessionId id, out ISessionFrames frames)
    {
        if (_byId.TryGetValue(id, out var actor))
        {
            frames = actor.Frames;
            return true;
        }

        frames = null!;
        return false;
    }

    /// <inheritdoc />
    public Task RunAsync(ITransportListener listener, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public ValueTask PollTimeoutsAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StopAcceptingAsync() => ValueTask.CompletedTask;

    /// <inheritdoc />
    public Task StopIngressAsync(TimeSpan timeout, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

/// <summary>A fixed session clock for a harness that drives ticks manually.</summary>
internal sealed class BenchmarkServerClock : IServerClock
{
    /// <inheritdoc />
    public long NowMilliseconds => 1_000;
}

/// <summary>An entry gate that admits every session, since the harness spawns each character itself.</summary>
internal sealed class AlwaysEntryGate : IWorldEntryGate
{
    /// <inheritdoc />
    public bool IsContentReady => true;

    /// <inheritdoc />
    public bool CanEnter(ZoneId zone) => true;
}

/// <summary>A drain sequence with no side effects, for benchmark sessions that never disconnect mid-run.</summary>
internal sealed class NoopDrainSteps : ISessionDrainSteps
{
    /// <inheritdoc />
    public ValueTask StopCommandsAsync(SessionDrainContext context, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask EnqueueCharacterSnapshotAsync(
        SessionDrainContext context,
        CancellationToken cancellationToken = default
    ) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask ReleaseAliasesAsync(SessionDrainContext context, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    /// <inheritdoc />
#pragma warning disable IDE0060 // Signature is required by ISessionDrainSteps.
#pragma warning disable CA1822 // Interface implementation keeps its instance method.
    public ValueTask LeavePartyAsync(SessionDrainContext context, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;
#pragma warning restore CA1822

    /// <inheritdoc />
#pragma warning disable CA1822 // Interface implementation keeps its instance method.
    public ValueTask CancelTradeAsync(SessionDrainContext context, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;
#pragma warning restore CA1822
#pragma warning restore IDE0060
}
