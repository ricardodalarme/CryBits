using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.GroundItems;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Server.Accounts;
using CryBits.Server.Saving;
using CryBits.Server.Tests.Saving;

namespace CryBits.Server.Tests.Integration;

/// <summary>
/// Proves the tick host's shutdown flush stores an unpicked ground stack with its owner, who gets it back.
/// </summary>
public sealed class DropShutdownTests
{
    [Fact]
    public async Task The_host_shutdown_flush_writes_the_returned_drop()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var harness = new RuntimeHarness();
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var loop = harness.Worker.RunAsync(lifetime.Token);
        try
        {
            var owner = TestData.Character("Alice");
            var key = new EntityKey(owner.Id);
            harness.Persistence.Roster.BindCharacter(key, owner);
            harness.Persistence.BeginTick(new Tick(1));

            var item = owner.State.Inventory[0].Item;
            var originalTotal = owner.State.Inventory.Sum(slot => slot.Amount);
            var afterDrop = InventoryState.Empty.WithSlot(0, new ItemStack(item, owner.State.Inventory[0].Amount - 1));
            var drop = new ItemDropCustody(
                owner.State.Zone,
                new EntityKey(Guid.CreateVersion7()),
                key,
                0,
                item,
                1,
                new Tick(1),
                afterDrop)
            {
                MaxStack = 10,
            };
            Assert.True(harness.Persistence.Ledger.TryRecordDrop(in drop));

            var spawn = TestSpawns.Spawn(owner, key);
            Assert.True(harness.Persistence.RequestSave(
                new CryBits.Server.Accounts.SessionCharacter(spawn), CharacterSavePriority.Disconnect));

            Assert.True(await harness.Host.FlushPersistenceAsync(TimeSpan.FromSeconds(10), ct));

            var written = Assert.Single(harness.Worker.Written, record => record.Id == owner.Id);
            var returned = PendingReturnKit.EnterAgain(written, key);
            Assert.Equal(originalTotal, PendingReturnKit.Total(returned));
        }
        finally
        {
            await lifetime.CancelAsync();
            await loop.WaitAsync(TimeSpan.FromSeconds(10), ct);
        }
    }
}
