using CryBits.Contracts.Components;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Persistence.Models;
using CryBits.Simulation.Systems.GroundItems;

namespace CryBits.Server.Tests.Integration;

/// <summary>
/// Proves the tick host's shutdown flush returns an unpicked ground stack to its owner's save before the
/// persistence boundary seals.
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
            harness.Persistence.BindCharacter(key, owner);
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
            Assert.True(harness.Persistence.TryRecordDrop(in drop));

            Assert.True(await harness.Host.FlushPersistenceAsync(TimeSpan.FromSeconds(10), ct));

            var written = Assert.Single(harness.Worker.Written, record => record.Id == owner.Id);
            Assert.Equal(originalTotal, written.State.Inventory.Sum(slot => slot.Amount));
        }
        finally
        {
            await lifetime.CancelAsync();
            await loop.WaitAsync(TimeSpan.FromSeconds(10), ct);
        }
    }
}
