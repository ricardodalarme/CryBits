using CryBits.Core.History;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Server.Tests.Domain.History;
using CryBits.Gameplay.Shared.Inventory;

namespace CryBits.Gameplay.Server.Tests.Systems.Inventory;

/// <summary>The item owner: one plan applies whole, respects reservations and writes the history reason.</summary>
public sealed class ItemChangesTests
{
    /// <summary>A failed step leaves the bag alone, a reserved slot is refused, and a committed plan is recorded.</summary>
    [Fact]
    public void A_plan_applies_whole_respects_reservations_and_records_its_reason()
    {
        var journal = new RecordingItemHistoryJournal();
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent(), new StubReservations(1), history: journal);
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Rock, 2), (InventoryTestKit.Gold, 5))
        );
        var items = new ItemChanges(new StubReservations(1), journal);
        var systemContext = zone.Context(1);
        var context = new ItemChangeContext(in systemContext);

        var failed = items.Begin(context, player);
        Assert.False(failed.Take(InventoryTestKit.Rock, 3));
        Assert.Equal(InventoryFailure.NotEnoughItems, failed.Failure);
        Assert.Equal(InventoryFailure.NotEnoughItems, items.Commit(context, in failed, "test_reason"));
        Assert.Equal(
            InventoryTestKit.Inventory((InventoryTestKit.Rock, 2), (InventoryTestKit.Gold, 5)),
            zone.World.Read<InventoryState>(player)
        );
        Assert.Empty(journal.Facts);

        var reserved = items.Begin(context, player);
        Assert.False(reserved.TakeAt(1, 1));
        Assert.Equal(InventoryFailure.ReservationConflict, reserved.Failure);
        Assert.Equal(InventoryFailure.ReservationConflict, items.Commit(context, in reserved, "test_reason"));

        var plan = items.Begin(context, player);
        Assert.True(plan.Take(InventoryTestKit.Rock, 2));
        Assert.True(plan.Give(InventoryTestKit.Plate, 1));
        Assert.Equal(InventoryFailure.None, items.Commit(context, in plan, "custom_reason"));
        Assert.Equal(
            InventoryTestKit.Inventory((InventoryTestKit.Plate, 1), (InventoryTestKit.Gold, 5)),
            zone.World.Read<InventoryState>(player)
        );
        Assert.Contains(journal.Facts, fact =>
            fact.Reason == "custom_reason"
            && fact.Kind == ItemHistoryKind.Destroyed
            && fact.Item == InventoryTestKit.Rock
            && fact.Amount == 2
        );
        Assert.Contains(journal.Facts, fact =>
            fact.Reason == "custom_reason"
            && fact.Kind == ItemHistoryKind.Created
            && fact.Item == InventoryTestKit.Plate
            && fact.Amount == 1
        );
    }
}
