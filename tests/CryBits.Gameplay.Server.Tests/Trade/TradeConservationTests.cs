using CryBits.Content.Definitions.Items;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Tests.Inventory;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Trade;
using CryBits.Simulation.Scheduling;
using CsCheck;

namespace CryBits.Gameplay.Server.Tests.Trade;

/// <summary>
/// Random players trade and drop in any order. Whatever they do, no item or gold is copied or lost.
/// A failure prints the shortest list of actions that shows it, and the seed that repeats it.
/// </summary>
public sealed class TradeConservationTests
{
    private const int Players = 3;

    private static readonly ContentId<ItemDefinition>[] Items =
    [
        InventoryTestKit.Gold,
        InventoryTestKit.Sword,
        InventoryTestKit.Rock,
        InventoryTestKit.Elixir,
    ];

    private enum Act
    {
        Invite,
        Offer,
        Confirm,
        Cancel,
        Drop,
        EndTick,
    }

    private readonly record struct Step(Act Act, int Player, int Other, int Slot, int Amount);

    // Offers, confirmations and the end of a tick come up more often, so that trades do finish.
    private static readonly Act[] WeightedActs =
    [
        Act.Invite,
        Act.Cancel,
        Act.Drop,
        Act.Offer,
        Act.Offer,
        Act.Confirm,
        Act.Confirm,
        Act.Confirm,
        Act.EndTick,
        Act.EndTick,
    ];

    private static readonly Gen<Step> Steps = Gen.Select(
        Gen.Int[0, WeightedActs.Length - 1].Select(index => WeightedActs[index]),
        Gen.Int[0, Players - 1],
        Gen.Int[1, Players - 1],
        Gen.Int[0, 4],
        Gen.Int[1, 6],
        (act, player, step, slot, amount) => new Step(act, player, (player + step) % Players, slot, amount)
    );

    /// <summary>The number of each item, in bags and on the ground, never changes.</summary>
    [Fact]
    public void Random_trades_and_drops_never_copy_or_lose_an_item()
    {
        var content = DomainTestKit.Content();
        var commits = 0;

        Steps
            .Array[1, 80]
            .Sample(
                steps =>
                {
                    var zone = new DomainZone(content);
                    EntityHandle[] players =
                    [
                        zone.AddPlayer(
                            1,
                            DomainTestKit.Inventory((InventoryTestKit.Gold, 10), (InventoryTestKit.Rock, 3))
                        ),
                        zone.AddPlayer(
                            2,
                            DomainTestKit.Inventory((InventoryTestKit.Sword, 1), (InventoryTestKit.Rock, 4))
                        ),
                        zone.AddPlayer(
                            3,
                            DomainTestKit.Inventory((InventoryTestKit.Elixir, 3), (InventoryTestKit.Gold, 7))
                        ),
                    ];
                    var before = Count(zone, players);
                    uint sequence = 0;
                    long tick = 1;

                    foreach (var step in steps.Append(new Step(Act.EndTick, 0, 0, 0, 0)))
                    {
                        var player = players[step.Player];
                        var other = players[step.Other];
                        sequence++;
                        switch (step.Act)
                        {
                            case Act.Invite:
                                zone.AddCommand(
                                    new PlayerCommand<InviteToTrade>(player, sequence, new InviteToTrade(other))
                                );
                                zone.AddCommand(
                                    new PlayerCommand<AcceptTrade>(other, sequence, new AcceptTrade(player))
                                );
                                break;
                            case Act.Offer:
                                zone.AddCommand(
                                    new PlayerCommand<OfferTrade>(
                                        player,
                                        sequence,
                                        new OfferTrade(other, step.Slot, step.Amount)
                                    )
                                );
                                break;
                            case Act.Confirm:
                                zone.AddCommand(
                                    new PlayerCommand<ConfirmTrade>(player, sequence, new ConfirmTrade(other, -1))
                                );
                                break;
                            case Act.Cancel:
                                zone.AddCommand(
                                    new PlayerCommand<CancelTrade>(player, sequence, new CancelTrade(other))
                                );
                                break;
                            case Act.Drop:
                                zone.AddCommand(
                                    new PlayerCommand<DropItem>(player, sequence, new DropItem(step.Slot, step.Amount))
                                );
                                break;
                            default:
                                zone.RunPhase(SystemPhase.GlobalDomain, tick++);
                                Interlocked.Add(ref commits, zone.Events<TradeCommittedEvent>().Length);
                                Assert.Equal(before, Count(zone, players));
                                break;
                        }
                    }
                },
                iter: 2_000
            );

        // Without finished trades the test would prove nothing.
        Assert.True(commits > 100, $"Only {commits} trades finished.");
    }

    private static int[] Count(DomainZone zone, EntityHandle[] players)
    {
        var totals = new int[Items.Length];
        foreach (var player in players)
        {
            var bag = zone.World.Read<InventoryState>(player);
            for (var slot = 0; slot < InventoryState.Capacity; slot++)
            {
                Add(totals, bag.GetSlot(slot).Item, bag.GetSlot(slot).Amount);
            }
        }

        foreach (var handle in zone.World.Query<GroundItem>())
        {
            var ground = zone.World.Read<GroundItem>(handle);
            Add(totals, ground.Item, ground.Amount);
        }

        return totals;
    }

    private static void Add(int[] totals, ContentId<ItemDefinition> item, int amount)
    {
        var index = Array.IndexOf(Items, item);
        if (index >= 0)
        {
            totals[index] += amount;
        }
    }
}
