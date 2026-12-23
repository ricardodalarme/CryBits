using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Persistence.Models;
using CryBits.Server.Characters;
using CryBits.Server.Persistence;

namespace CryBits.Server.Tests.Durability;

/// <summary>Enters a saved character again on a fresh persistence boundary, as after a restart or a kill.</summary>
internal static class PendingReturnKit
{
    public static CharacterRecord EnterAgain(CharacterRecord saved, EntityKey key)
    {
        var persistence = new TickCharacterPersistence(new NullWorker(), new TickRate(30));
        var spawn = CharacterStateMapper.ToSpawn(saved, key, 0);
        Assert.True(spawn.IsSuccess);
        return persistence.ReturnPending(spawn.Value).Record;
    }

    public static int Total(CharacterRecord record) => record.State.Inventory.Sum(slot => slot.Amount);

    private sealed class NullWorker : ICharacterPersistenceWorker
    {
        public int SavedCount => 0;

        public int FailedCount => 0;

        public Task RunAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public bool TryEnqueue(CharacterRecord record, bool disconnectPriority) => true;

        public bool HasPending(Guid characterId) => false;

        public bool CanEnqueueTrades(int count) => true;

        public bool TryEnqueueJointSave(
            CharacterRecord first,
            CharacterRecord second,
            string changeType,
            string changeJson,
            Guid changeId,
        System.Collections.Immutable.ImmutableArray<CryBits.Persistence.Models.ItemHistoryRecord> history = default) => true;

        public bool IsJointSavePending(Guid changeId) => false;

        public Task<bool> FlushAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
    }
}
