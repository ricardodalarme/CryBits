using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Persistence.Models;
using CryBits.Server.Characters;
using CryBits.Server.Persistence;

namespace CryBits.Server.Tests.Integration;

/// <summary>
/// Covers the single-source character persistence binding: the tick-boundary spawn binds once and the
/// later observer registration must not reset the played-time origin.
/// </summary>
public sealed class CharacterPersistenceBindingTests
{
    [Fact]
    public async Task Rebinding_the_same_key_and_record_does_not_reset_played_time()
    {
        var worker = new RecordingWorker();
        var persistence = new TickCharacterPersistence(
            worker,
            new TickRate(30),
            new TickPersistenceOptions { Capacity = 16, DebounceSeconds = 1 });
        CharacterRecord record = TestData.Character() with { Version = 0 };
        var key = new EntityKey(record.Id);
        persistence.BeginTick(new Tick(10));

        Assert.True(persistence.Roster.EnsureCharacterBound(key, record));
        persistence.BeginTick(new Tick(25));
        Assert.False(persistence.Roster.EnsureCharacterBound(key, record));

        var spawn = CharacterStateMapper.ToSpawn(record, key, accessLevel: 0);
        Assert.True(spawn.IsSuccess, spawn.IsFailure ? spawn.Error.Code : string.Empty);
        Assert.True(
            persistence.RequestSave(
                CharacterStateMapper.ToSnapshot(spawn.Value),
                CharacterSavePriority.Disconnect));
        Assert.True(
            await persistence.Scheduler.FlushAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));

        CharacterRecord saved = Assert.Single(worker.Written);
        Assert.Equal(record.State.PlayedTicks + 15, saved.State.PlayedTicks);
        Assert.Equal(record.Version, saved.Version);
    }

    private sealed class RecordingWorker : ICharacterPersistenceWorker
    {
        public List<CharacterRecord> Written { get; } = [];

        public int SavedCount => Written.Count;

        public int FailedCount => 0;

        public Task RunAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public bool TryEnqueue(CharacterRecord record, bool disconnectPriority)
        {
            Written.Add(record);
            return true;
        }

        public bool HasPending(Guid characterId) => false;

        public bool CanEnqueueTrades(int count) => true;

        public bool TryEnqueueJointSave(
            CharacterRecord first,
            CharacterRecord second,
            string changeType,
            string changeJson,
            Guid changeId,
        System.Collections.Immutable.ImmutableArray<CryBits.Persistence.Models.ItemHistoryRecord> history = default) => false;

        public bool IsJointSavePending(Guid changeId) => false;

        public Task<bool> FlushAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
    }
}
